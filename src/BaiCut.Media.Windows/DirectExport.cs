using System.Diagnostics;
using BaiCut.Core;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.MediaFoundation;
using Windows.Media.MediaProperties;
using Windows.Storage;

namespace BaiCut.Media.Windows;

public static partial class EditorMedia
{
    internal static Action<string>? ExportTrace { get; set; }

    // One strictly ordered batch owns the device, decoders and composition
    // textures. A new sink still starts each independently recoverable GOP.
    // Nothing here is shared across jobs or held by the undo stack.
    private sealed class PictureBatch : IDisposable
    {
        internal PreviewScene? Scene;
        internal IReadOnlyList<KeyboardWindow>? Keys;
        internal List<PreviewRun>? Runs;
        internal ID3D11Device Device=null!;
        internal ID3D11DeviceContext Context=null!;
        internal ExportCanvas Canvas=null!;
        internal Nv12Converter Convert=null!;
        private bool _foundation;
        internal void Open(CaptureCodec codec,EditSnapshot edit,PreviewScene scene,CaptureSize size,
            IReadOnlyList<KeyboardWindow> keys,int fps)
        {
            if(Device!=null)return;
            Vortice.MediaFoundation.MediaFactory.MFStartup().CheckError();
            _foundation=true;
            Device=GraphicsDevices.Open(codec);
            Context=Device.ImmediateContext;
            using var guard=Context.QueryInterface<ID3D11Multithread>();
            guard.SetMultithreadProtected(true);
            Canvas=new(Device,Context,edit,scene,size,keys,fps);
            Convert=new(Device,Context,(uint)size.Width,(uint)size.Height,(uint)fps);
        }
        public void Dispose()
        {
            Convert?.Dispose();Canvas?.Dispose();
            Context?.Dispose();Device?.Dispose();
            if(_foundation)Vortice.MediaFoundation.MediaFactory.MFShutdown();
        }
    }

    // As in DogSC's DirectExportPipeline, the immutable edit decides the scene,
    // the output clock decides PTS, and each movie has its own reader. A driver
    // that cannot service this job falls back before any file is published.
    private static async Task<bool> DirectExport(EditSnapshot edit,IReadOnlyDictionary<Guid,VideoAsset> videos,
        IReadOnlyDictionary<Guid,StudioTrack>? tracks,CaptureSize size,ExportSettings request,string tmp,
        IProgress<double>? progress,IProgress<string>? status,CancellationToken token,RenderSlice? slice=null,PictureBatch? batch=null)
    {
        if (request.Fps is not (30 or 60) || edit.Duration <= 0 || File.Exists(tmp)) return false;
        bool completed=false;
        var trace=ExportTrace;
        long started=trace==null?0:Stopwatch.GetTimestamp();
        void Phase(string name) => trace?.Invoke($"{name} at {Stopwatch.GetElapsedTime(started).TotalMilliseconds:F1} ms");
        try
        {
            tracks??=new Dictionary<Guid,StudioTrack>();
            var scene=batch?.Scene??new PreviewScene(edit,tracks,size);
            if(batch?.Scene==null)
            {
                if(scene.Items.Any(x=>x.Video!=null&&!LocalFrames.CanRead(x.Video))||
                    edit.Clips.Any(c=>!LocalFrames.CanRead(videos[c.SourceId])))return false;
                Phase("Scene");
                await WarmLens(edit,videos,token);
            }
            var keys=batch?.Keys??(edit.Keys.Enabled&&edit.Keys.Opacity>0
                ?KeyboardHintTrack.Resolve(edit,id=>videos.TryGetValue(id,out var a)?a.Keys:null):[]);
            var sounds=slice==null?await InteractionAudio.Soundtrack(edit,videos,token):null;
            var audio=slice==null?ExportMixer.Prepare(edit,videos,tracks,sounds):[];
            Phase("Tracks");
            var runs=batch?.Runs??new List<PreviewRun>();
            if(runs.Count==0)
            {
                long start=0;
                foreach(var cut in Consecutive(edit))
                {
                    token.ThrowIfCancellationRequested();
                    var asset=videos[cut.SourceId];
                    var style=edit.Look.ForClip(cut);
                    var rect=style.Frame(size,asset.Width,asset.Height,cut.Rotation);
                    var controls=asset.Effect(cut,start,edit.Look,LensFor(edit,videos,cut))?.Properties;
                    runs.Add(new(asset,start,cut.Start,start,controls,rect,style));
                    start+=cut.Length;
                }
                if(batch!=null){batch.Scene=scene;batch.Runs=runs;batch.Keys=keys;}
            }
            var grid=new ExportGrid(edit.Duration,request.Fps);
            long firstFrame=slice?.First??0,frameCount=slice?.Frames??grid.Frames;
            long videoStart=slice?.Start??0,step=90000/request.Fps;
            var codec=request.Codec==ExportCodec.Hevc ? CaptureCodec.Hevc : CaptureCodec.H264;

            Phase("Timeline");
            // SourceReader and sink calls may block. Keep the thread pool
            // available for UI dispatch, decoding thumbnails and cancellation.
            await Task.Factory.StartNew(() =>
            {
                Phase("Dispatch");
                Render();
            },token,TaskCreationOptions.LongRunning|TaskCreationOptions.DenyChildAttach,TaskScheduler.Default);
            void Render()
            {
                Phase("Plan");
                using var single=batch==null?new PictureBatch():null;
                var pipeline=batch??single!;
                pipeline.Open(codec,edit,scene,size,keys,request.Fps);
                var gpu=pipeline.Device;
                Phase("Adapter");
                using var dxgi=gpu.QueryInterface<IDXGIDevice>();
                using var board=dxgi.GetAdapter();
                string adapter=board.Description.Description.Trim();
                string label="D3D11 合成 · "+adapter;
                status?.Report(label);
                using var deadline=new PresentationTimer(token.WaitHandle);
                var pacer=new ExportPacer(dxgi,label,status,(long)size.Width*size.Height,deadline);
                pacer.Priority(CaptureActivity.Active);
                var encoder=CaptureEncoding.Plan(codec,true,false);
                HardwareVideo.Write(gpu,(uint)size.Width,(uint)size.Height,(uint)request.Fps,tmp,
                    audio.Length>0, false,encoder,(pool,send,sendAudio)=>
                {
                    Phase("Encoder");
                    var canvas=pipeline.Canvas;
                    var output=pipeline.Convert;
                    using var mixer=new ExportMixer(audio,token);
                    int run=0,traced=-1;
                    long reportAt=0, emptied=0;
                    long leaseTicks=0,renderTicks=0,outputTicks=0,writeTicks=0,mixTicks=0;
                    bool time=ExportTrace!=null;
                    IMFSample? reserved=null;
                    IMFSample Reserve()
                    {
                        if(reserved!=null)return reserved;
                        long start=time?Stopwatch.GetTimestamp():0;
                        reserved=Lease(pool,token,deadline,ref emptied);
                        if(time)leaseTicks+=Stopwatch.GetTimestamp()-start;
                        return reserved;
                    }
                    Func<IMFSample> target=Reserve;
                    for (long i=firstFrame;i<firstFrame+frameCount;i++)
                    {
                        token.ThrowIfCancellationRequested();
                        pacer.Next(token);
                        canvas.Recording=pacer.Recording;
                        var frame=grid.At(i);
                        while (run+1<runs.Count && runs[run+1].From<=frame.Start) run++;
                        int after=run;
                        while (after+1<runs.Count && runs[after+1].From<=frame.End) after++;
                        long? next=frame.End<grid.End && runs[after].Source==runs[run].Source
                            ? runs[after].SourceStart+frame.End-runs[after].From : null;
                        bool cut=time && traced!=run;
                        long cutTime=cut?RecordingSession.Now:0;
                        long a=time?Stopwatch.GetTimestamp():0;
                        long waited=leaseTicks;
                        // Only clean NV12 copies need an output before rendering.
                        // While the encoder is busy the GPU can prepare the next
                        // decorated frame on the existing composition surface.
                        bool native;
                        try { native=canvas.Render(runs[run],frame.Start,next,target,token); }
                        catch { reserved?.Dispose(); throw; }
                        using var sample=Reserve();
                        reserved=null;
                        long b=time?Stopwatch.GetTimestamp():0;
                        if(!native)output.Convert(canvas.Image,sample);
                        sample.SampleTime=EditSession.Time(frame.Start-videoStart).Ticks;
                        // Cache blocks have a constant grid. When muxing, the final
                        // sample is trimmed to the project's exact duration again.
                        sample.SampleDuration=EditSession.Time((slice==null?frame.End:frame.Start+step)-videoStart).Ticks-sample.SampleTime;
                        long c=time?Stopwatch.GetTimestamp():0;
                        send(sample);
                        long d=time?Stopwatch.GetTimestamp():0;
                        if (sendAudio!=null) mixer.Through(frame.End,sendAudio,token);
                        if(time)
                        {
                            if(cut)
                            {
                                traced=run;
                                ExportTrace?.Invoke($"Cut {run} ticks={cutTime} frame={i} render={Ms(b-a)} ms preroll={canvas.MainPreroll} decoder={canvas.MainDecode} concurrent={canvas.Recording}");
                            }
                            renderTicks+=b-a-(leaseTicks-waited);outputTicks+=c-b;writeTicks+=d-c;mixTicks+=Stopwatch.GetTimestamp()-d;
                        }
                        if(time && i==0)Phase("First sample");
                        if (Environment.TickCount64>=reportAt)
                        {
                            progress?.Report((i+1-firstFrame)*99d/frameCount);
                            reportAt=Environment.TickCount64+75;
                        }
                    }
                    Phase("Last sample");
                    static long Ms(long ticks)=>ticks*1000/Stopwatch.Frequency;
                    ExportTrace?.Invoke($"Worker ms: pool={Ms(leaseTicks)} scene={Ms(renderTicks)} (main={Ms(canvas.MainTicks)} pip={Ms(canvas.InsetTicks)} layers={Ms(canvas.BatchTicks)} submit={Ms(canvas.SubmitTicks)}) NV12={Ms(outputTicks)} writer={Ms(writeTicks)} mix={Ms(mixTicks)}.");
                    ExportTrace?.Invoke($"In-place overlays {canvas.DirectOverlays}/{grid.Frames}. Shared angles {canvas.SharedAngles}.");
                    if(emptied>0) ExportTrace?.Invoke($"Encoder backpressure waits {emptied}.");
                    if(canvas.ReboundAngles>0)ExportTrace?.Invoke($"Reassigned {canvas.ReboundAngles} adjacent angle readers.");
                    if(canvas.PlanarDraws>0) ExportTrace?.Invoke($"Planar draws {canvas.PlanarDraws}.");
                    if(canvas.BufferedAngles>0) ExportTrace?.Invoke($"Timestamp matched {canvas.BufferedAngles} inset frames.");
                    if(canvas.NativeFrames>0) ExportTrace?.Invoke($"Native NV12 {canvas.NativeFrames}/{grid.Frames}.");
                    if (canvas.ReusedFrames>0) ExportTrace?.Invoke($"Reused {canvas.ReusedFrames} stable compositions.");
                    if (pacer.LimitedFrames>0)
                        ExportTrace?.Invoke($"Capture priority on {pacer.LimitedFrames}/{grid.Frames} frames.");
                    status?.Report(pacer.WaitedMilliseconds>0
                        ? $"{label}\n并行录屏让行 {pacer.WaitedMilliseconds/1000d:0.0} 秒"
                        : label);
                    return true;
                }, export:true, describeEncoder:name=>
                {
                    label="D3D11 合成 · "+adapter+"\n"+name;
                    status?.Report(label);
                });
                Phase("Finalized");
            }

            Phase("Released");
            token.ThrowIfCancellationRequested();
            var target=await StorageFile.GetFileFromPathAsync(tmp);
            var profile=await MediaEncodingProfile.CreateFromFileAsync(target).AsTask(token);
            var info=await target.Properties.GetVideoPropertiesAsync().AsTask(token);
            var video=profile.Video;
            if (video==null || video.Width!=size.Width || video.Height!=size.Height ||
                (profile.Audio!=null)!=(audio.Length>0) || video.FrameRate.Denominator==0 ||
                Math.Abs((info.Duration-EditSession.Time(slice==null?grid.End:step*frameCount)).TotalSeconds)>Math.Max(.05,1.5/request.Fps))
                throw new InvalidDataException("Unexpected encoded track format or duration.");
            Phase("Verified");
            progress?.Report(100);
            completed=true;
            return true;
        }
        catch (Exception error) when (!token.IsCancellationRequested &&
            error is not (OperationCanceledException or OutOfMemoryException))
        {
            ExportTrace?.Invoke(error.ToString());
            return false;
        }
        finally { if (!completed && File.Exists(tmp)) File.Delete(tmp); }
    }

    // The recording callback drops on pressure. Offline export always waits
    // for a returned texture; it must never drop a requested output frame.
    private static IMFSample Lease(IMFVideoSampleAllocatorEx pool,CancellationToken token,PresentationTimer deadline,ref long emptied)
    {
        var start=Stopwatch.GetTimestamp();
        for (;;)
        {
            token.ThrowIfCancellationRequested();
            try { return pool.AllocateSample(); }
            catch (SharpGen.Runtime.SharpGenException e) when (e.ResultCode==Vortice.MediaFoundation.ResultCode.SampleallocatorEmpty)
            {
                if (Stopwatch.GetElapsedTime(start).TotalSeconds>3) throw new TimeoutException("Encoder held the entire texture pool.");
                ++emptied;
                if (deadline.Signaled(1)) token.ThrowIfCancellationRequested();
            }
        }
    }
}

internal sealed class ExportPacer(IDXGIDevice gpu,string label,IProgress<string>? status,long pixels,PresentationTimer deadline)
{
    private long _refresh;
    private bool _recording;
    public bool Recording=>_recording;
    private readonly ExportCadence _clock=new();
    internal long LimitedFrames { get; private set; }
    internal long WaitedMilliseconds { get; private set; }
    private static long Now=>Stopwatch.GetElapsedTime(0).Ticks/TimeSpan.TicksPerMillisecond;

    // Also lower the device priority before the sink allocates 4K surfaces.
    internal void Priority(bool active)
    {
        if (_recording==active) return;
        _recording=active;
        _=gpu.SetGPUThreadPriority(active?-5:0);
        status?.Report(active?"录制优先 · 后台导出":label);
    }

    public void Next(CancellationToken token)
    {
        long now=Now;
        if (!_recording && now<_refresh) return;
        while(true)
        {
            bool active=CaptureActivity.Read(out bool pressure);
            int delay=_clock.Delay(now,active,pressure,pixels);
            Priority(active);
            if(!active){_refresh=now+50;return;}
            if(delay==0)break;
            if(deadline.Signaled(Math.Min(delay,80))) token.ThrowIfCancellationRequested();
            long wake=Now;
            WaitedMilliseconds+=wake-now;
            now=wake;
        }
        _clock.Submitted(now);
        ++LimitedFrames;
    }
}

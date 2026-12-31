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

    // As in DogSC's DirectExportPipeline, the immutable edit decides the scene,
    // the output clock decides PTS, and each movie has its own reader. A driver
    // that cannot service this job falls back before any file is published.
    private static async Task<bool> DirectExport(EditSnapshot edit,IReadOnlyDictionary<Guid,VideoAsset> videos,
        IReadOnlyDictionary<Guid,StudioTrack>? tracks,CaptureSize size,ExportSettings request,string tmp,
        IProgress<double>? progress,IProgress<string>? status,CancellationToken token)
    {
        if (request.Fps is not (30 or 60) || edit.Duration <= 0 || File.Exists(tmp)) return false;
        bool completed=false;
        try
        {
            tracks??=new Dictionary<Guid,StudioTrack>();
            var scene=new PreviewScene(edit, tracks,size);
            if (scene.Items.Any(x=>x.Video!=null && !LocalFrames.CanRead(x.Video)) ||
                edit.Clips.Any(c=>!LocalFrames.CanRead(videos[c.SourceId]))) return false;
            await WarmLens(edit,videos,token);
            var keys=edit.Keys.Enabled && edit.Keys.Opacity>0
                ? KeyboardHintTrack.Resolve(edit,id=>videos.TryGetValue(id,out var a)?a.Keys:null) : [];
            var sounds=await InteractionAudio.Soundtrack(edit,videos,token);
            var audio=ExportMixer.Prepare(edit,videos,tracks,sounds);
            var runs=new List<PreviewRun>();
            long start=0;
            foreach (var cut in Consecutive(edit))
            {
                token.ThrowIfCancellationRequested();
                var asset=videos[cut.SourceId];
                var rect=edit.Look.Frame(size,asset.Width,asset.Height);
                var controls=asset.Effect(cut,start,edit.Look,LensFor(edit,videos,cut))?.Properties;
                runs.Add(new(asset,start,cut.Start,start,controls,rect));
                start+=cut.Length;
            }
            var grid=new ExportGrid(edit.Duration,request.Fps);
            var codec=request.Codec==ExportCodec.Hevc ? CaptureCodec.Hevc : CaptureCodec.H264;

            await Task.Run(() =>
            {
                using var gpu=GraphicsDevices.Open(codec);
                using var context=gpu.ImmediateContext;
                using var guard=context.QueryInterface<ID3D11Multithread>();
                guard.SetMultithreadProtected(true);
                using var dxgi=gpu.QueryInterface<IDXGIDevice>();
                using var board=dxgi.GetAdapter();
                string adapter=board.Description.Description.Trim();
                string label="D3D11 合成 · "+adapter;
                status?.Report(label);
                var encoder=CaptureEncoding.Plan(codec,true,false);
                HardwareVideo.Write(gpu,(uint)size.Width,(uint)size.Height,(uint)request.Fps,tmp,
                    audio.Length>0, false,encoder,(pool,send,sendAudio)=>
                {
                    using var canvas=new ExportCanvas(gpu,context,edit,scene,size,keys);
                    using var output=new Nv12Converter(gpu,context,(uint)size.Width,(uint)size.Height,(uint)request.Fps);
                    using var mixer=new ExportMixer(audio);
                    var pacer=new ExportPacer(dxgi,label,status,(long)size.Width*size.Height);
                    int run=0;
                    long reportAt=0;
                    for (long i=0;i<grid.Frames;i++)
                    {
                        token.ThrowIfCancellationRequested();
                        pacer.Next(token);
                        var frame=grid.At(i);
                        while (run+1<runs.Count && runs[run+1].From<=frame.Start) run++;
                        canvas.Render(runs[run],frame.Start,token);
                        using var sample=Lease(pool,token);
                        output.Convert(canvas.Image,sample);
                        sample.SampleTime=EditSession.Time(frame.Start).Ticks;
                        sample.SampleDuration=EditSession.Time(frame.End).Ticks-sample.SampleTime;
                        send(sample);
                        if (sendAudio!=null) mixer.Through(frame.End,sendAudio,token);
                        if (Environment.TickCount64>=reportAt)
                        {
                            progress?.Report((i+1)*99d/grid.Frames);
                            reportAt=Environment.TickCount64+75;
                        }
                    }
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
            },token);

            token.ThrowIfCancellationRequested();
            var target=await StorageFile.GetFileFromPathAsync(tmp);
            var profile=await MediaEncodingProfile.CreateFromFileAsync(target).AsTask(token);
            var info=await target.Properties.GetVideoPropertiesAsync().AsTask(token);
            var video=profile.Video;
            if (video==null || video.Width!=size.Width || video.Height!=size.Height ||
                (profile.Audio!=null)!=(audio.Length>0) || video.FrameRate.Denominator==0 ||
                Math.Abs((info.Duration-EditSession.Time(grid.End)).TotalSeconds)>Math.Max(.05,1.5/request.Fps))
                throw new InvalidDataException("Unexpected encoded track format or duration.");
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
    private static IMFSample Lease(IMFVideoSampleAllocatorEx pool,CancellationToken token)
    {
        var start=Stopwatch.GetTimestamp();
        for (;;)
        {
            token.ThrowIfCancellationRequested();
            try { return pool.AllocateSample(); }
            catch (SharpGen.Runtime.SharpGenException e) when (e.ResultCode==Vortice.MediaFoundation.ResultCode.SampleallocatorEmpty)
            {
                if (Stopwatch.GetElapsedTime(start).TotalSeconds>3) throw new TimeoutException("Encoder held the entire texture pool.");
                token.WaitHandle.WaitOne(1);
            }
        }
    }
}

internal sealed class ExportPacer(IDXGIDevice gpu,string label,IProgress<string>? status,long pixels)
{
    private long _refresh,_next;
    private bool _recording;
    private int _interval;
    internal long LimitedFrames { get; private set; }
    internal long WaitedMilliseconds { get; private set; }

    public void Next(CancellationToken token)
    {
        long now=Environment.TickCount64;
        if (now>=_refresh)
        {
            bool active=CaptureActivity.Read(out bool pressure);
            _interval=CaptureLoad.ExportInterval(active,pressure,pixels);
            _refresh=now+60;
            if (_recording!=active)
            {
                _recording=active;
                _=gpu.SetGPUThreadPriority(active?-4:0);
                _next=0;
                status?.Report(active?"录制优先 · 后台导出":label);
            }
        }
        if (!_recording) return;
        ++LimitedFrames;
        if (now<_next)
        {
            if(token.WaitHandle.WaitOne((int)(_next-now))) token.ThrowIfCancellationRequested();
            WaitedMilliseconds+=Environment.TickCount64-now;
        }
        _next=Environment.TickCount64+_interval;
    }
}

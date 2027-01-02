using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using BaiCut.Core;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using Windows.Media.MediaProperties;
using Windows.Storage.Streams;
using static Vortice.MediaFoundation.MediaFactory;

namespace BaiCut.Media.Windows;

public static partial class ProductionCapture
{
    // CPU frame sources only for the optional intra-frame .mov path.
    // The camera callback makes one bounded copy and never waits for disk,
    // the encoder or the UI. The dedicated writer owns all captured slots.
    internal sealed class CameraPipe : IAsyncDisposable
    {
        private sealed class Slot
        {
            internal readonly byte[] Pixels;
            internal readonly IBuffer Buffer;
            internal long Stamp;
            public Slot(int length)
            {
                Pixels=GC.AllocateUninitializedArray<byte>(length);
                Buffer=Pixels.AsBuffer();
            }
        }
        private readonly int _width,_height;
        private readonly bool _mirror;
        private readonly Action<string> _failure;
        private readonly CaptureClock _clock=new();
        private readonly FramePacer _pacer=new(30);
        private readonly object _capture=new();
        private readonly ConcurrentQueue<Slot> _free=[];
        private readonly BlockingCollection<Slot> _frames=new(4);
        private readonly TaskCompletionSource _open=new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _first=new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Task _drain;
        private SessionAudio? _input;
        private MediaFrameReader? _reader;
        private bool _reading,_ended,_started,_disposed;
        private long _lastSample;
        private int _dropped;
        public long Written {get;private set;}
        public int Dropped=>Volatile.Read(ref _dropped);

        private CameraPipe(string path,int w,int h,bool mirror,RecordingOptions options,Action<string> failure)
        {
            if(!Available)throw new NotSupportedException("缺少 ProRes 组件，请使用完整安装包。");
            if(w is <64 or >1920||h is <64 or >1920||((w|h)&1)!=0||w*h>1920*1080)
                throw new InvalidDataException("摄像头画面尺寸不可用。");
            _width=w;_height=h;_mirror=mirror;_failure=failure;
            for(int i=0;i<4;i++)_free.Enqueue(new(w*h*4));
            _drain=Task.Factory.StartNew(()=>Write(path,options),CancellationToken.None,
                TaskCreationOptions.LongRunning|TaskCreationOptions.DenyChildAttach,TaskScheduler.Default);
        }

        internal static async Task<CameraPipe> Open(string path,int w,int h,bool mirror,RecordingOptions options,Action<string> failure)
        {
            var pipe=new CameraPipe(path,w,h,mirror,options,failure);
            try{await pipe._open.Task;return pipe;}
            catch{await pipe.DisposeAsync();throw;}
        }

        internal static async Task<CameraPipe> Record(MediaCapture device,string path,RecordingOptions options,bool mirror,
            Action<string> failure,Func<bool>? cancel)
        {
            var source=device.FrameSources.Values.Where(f=>f.Info.SourceKind==MediaFrameSourceKind.Color&&
                f.Info.MediaStreamType is MediaStreamType.VideoRecord or MediaStreamType.VideoPreview)
                .OrderByDescending(f=>f.Info.MediaStreamType==MediaStreamType.VideoRecord)
                .FirstOrDefault()??throw new NotSupportedException("无法读取彩色视频流。");
            var wanted=source.SupportedFormats.Where(f=>f.VideoFormat!=null&&f.FrameRate.Denominator>0&&
                f.VideoFormat.Height==options.Resolution&&f.VideoFormat.Width==options.Resolution*16/9)
                .MinBy(f=>Math.Abs((double)f.FrameRate.Numerator/f.FrameRate.Denominator-30));
            if(wanted!=null)
            {
                try{await source.SetFormatAsync(wanted);}
                catch(Exception e)when(e is COMException or ArgumentException or NotSupportedException){ }
            }
            var video=source.CurrentFormat.VideoFormat;
            if(video==null||video.Width<64||video.Height<64)throw new InvalidDataException("所选摄像头没有有效画面。");
            double scale=Math.Min(1d,Math.Min(options.Resolution*16d/9/Math.Max(video.Width,video.Height),
                (double)options.Resolution/Math.Min(video.Width,video.Height)));
            int w=(int)Math.Round(video.Width*scale)&~1,h=(int)Math.Round(video.Height*scale)&~1;
            if(cancel?.Invoke()==true)throw new OperationCanceledException();
            var pipe=await Open(path,w,h,mirror,options,failure);
            try
            {
                var size=new BitmapSize{Width=(uint)w,Height=(uint)h};
                var reader=pipe._reader=await device.CreateFrameReaderAsync(source,MediaEncodingSubtypes.Bgra8,size);
                reader.AcquisitionMode=MediaFrameReaderAcquisitionMode.Realtime;
                reader.FrameArrived+=pipe.Arrived;
                if(cancel?.Invoke()==true)throw new OperationCanceledException();
                if(await reader.StartAsync()!=MediaFrameReaderStartStatus.Success)
                    throw new NotSupportedException("无法读取 ProRes 摄像头画面，请检查设备格式。");
                pipe._reading=true;
                await pipe._first.Task.WaitAsync(TimeSpan.FromSeconds(7));
                if(cancel?.Invoke()==true)throw new OperationCanceledException();
                return pipe;
            }
            catch{await pipe.DisposeAsync();throw;}
        }

        private void Arrived(MediaFrameReader reader,MediaFrameArrivedEventArgs args)
        {
            try
            {
                using var frame=reader.TryAcquireLatestFrame();
                using var image=frame?.VideoMediaFrame?.SoftwareBitmap;
                if(image==null)return;
                long now=RecordingSession.Now,stamp=frame!.SystemRelativeTime?.Ticks??now;
                Send(image,stamp<=now&&stamp>now-TimeSpan.TicksPerSecond?stamp:now);
            }
            catch(Exception e)
            {
                lock(_capture)if(_ended)return;
                _failure(e.Message);
                _first.TrySetException(e);
            }
        }

        internal bool Send(SoftwareBitmap image,long stamp)
        {
            if(!Monitor.TryEnter(_capture)){Interlocked.Increment(ref _dropped);return false;}
            try
            {
                if(_ended)return false;
                if(image.BitmapPixelFormat!=BitmapPixelFormat.Bgra8||image.PixelWidth!=_width||image.PixelHeight!=_height)
                    throw new InvalidDataException("摄像头画面格式已变化。");
                if(!_started){_clock.Start(stamp);_started=true;}
                if(!_clock.Map(stamp,out long pts)||!_pacer.Accept(pts))return false;
                if(!_free.TryDequeue(out var slot)){Interlocked.Increment(ref _dropped);return false;}
                try
                {
                    image.CopyToBuffer(slot.Buffer);
                    slot.Stamp=pts;
                    if(!_frames.TryAdd(slot)){Interlocked.Increment(ref _dropped);return false;}
                    slot=null;Interlocked.Exchange(ref _lastSample,pts);
                    _first.TrySetResult();return true;
                }
                finally{if(slot!=null)_free.Enqueue(slot);}
            }
            finally{Monitor.Exit(_capture);}
        }

        private unsafe void Picture(nint writer,Slot frame,long end)
        {
            if(_mirror)
            {
                var pixels=MemoryMarshal.Cast<byte,uint>(frame.Pixels.AsSpan());
                for(int i=0;i<_height;i++)pixels.Slice(i*_width,_width).Reverse();
            }
            fixed(byte* p=frame.Pixels)
                Check(bc_pr_picture(writer,(nint)p,_width*4,frame.Stamp,Math.Max(1000,end-frame.Stamp)));
            Written++;
            _free.Enqueue(frame);
        }

        private void Write(string path,RecordingOptions options)
        {
            bool foundation=false;
            nint writer=0;
            try
            {
                MFStartup().CheckError();foundation=true;
                int reserve=RecordingBudget.ReserveMiB(CaptureEncoding.Plan(CaptureCodec.ProRes422,false,false)
                    .Bitrate((uint)_width,(uint)_height,30));
                RecordingSession.CheckSpace(options.Directory,reserve);
                using var audio=new SessionAudio(_clock,options,_failure,0);
                if(options.Microphone&&!audio.Enabled)throw new NotSupportedException("无法打开所选的录音输入。");
                _input=audio;
                Check(bc_pr_open(path,_width,_height,30,audio.Enabled?1:0,Math.Clamp(Environment.ProcessorCount/3,1,4),out writer));
                _open.TrySetResult();
                Action<Vortice.MediaFoundation.IMFSample>? sound=audio.Enabled?sample=>SendAudio(writer,sample):null;
                Slot? pending=null;
                long nextCheck=5*TimeSpan.TicksPerSecond;
                while(!_frames.IsCompleted)
                {
                    if(!_frames.TryTake(out var frame,500))
                    {
                        if(_clock.Elapsed(RecordingSession.Now)-Interlocked.Read(ref _lastSample)>5*TimeSpan.TicksPerSecond)
                            throw new TimeoutException("摄像头超过 5 秒没有送出画面。");
                        continue;
                    }
                    if(pending!=null)Picture(writer,pending,frame.Stamp);
                    pending=frame;
                    audio.WriteThrough(frame.Stamp,false,sound);
                    if(frame.Stamp>=nextCheck)
                    {
                        RecordingSession.CheckSpace(options.Directory,reserve);
                        nextCheck=frame.Stamp+TimeSpan.TicksPerSecond*5;
                    }
                }
                if(pending!=null)
                {
                    long end=Math.Max(pending.Stamp+1000,_clock.Elapsed(RecordingSession.Now));
                    Picture(writer,pending,end);
                    audio.WriteThrough(end,true,sound);
                }
            }
            catch(Exception e)
            {
                _failure(e.Message);
                _open.TrySetException(e);
                if(_reader!=null)_first.TrySetException(e);
                throw;
            }
            finally
            {
                _input=null;
                int error=writer==0?0:bc_pr_close(writer);
                if(foundation)MFShutdown();
                if(error<0)_failure("写入 ProRes 摄像头文件失败。");
            }
        }

        internal Task Follow(bool chinese,Func<int> epoch,Action<string> heard,CancellationToken token)=>
            (_input??throw new InvalidOperationException("录音未开启")).Follow(chinese,epoch,heard,token);
        internal void Pause(bool paused,long now)
        {
            lock(_capture){if(paused)_clock.Pause(now);else _clock.Resume(now);}
        }
        internal async Task Finish(long stamp)
        {
            lock(_capture)
            {
                if(!_ended){_clock.Stop(stamp);_ended=true;_frames.CompleteAdding();}
            }
            if(_reader!=null)
            {
                var reader=_reader;_reader=null;reader.FrameArrived-=Arrived;
                try{if(_reading)await reader.StopAsync();}
                catch(Exception e){_failure(e.Message);}
                finally{reader.Dispose();}
            }
            await _drain;
        }
        public async ValueTask DisposeAsync()
        {
            if(_disposed)return;
            _disposed=true;
            try{await Finish(RecordingSession.Now);}
            finally{_frames.Dispose();_free.Clear();}
        }
    }

    private static void SendAudio(nint writer,Vortice.MediaFoundation.IMFSample sample)
    {
        using var input=sample.GetBufferByIndex(0);
        input.Lock(out var bytes,out _,out var length);
        try{Check(bc_pr_audio(writer,bytes,(int)length));}
        finally{input.Unlock();}
    }
}

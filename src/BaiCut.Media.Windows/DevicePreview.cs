using System.Runtime.InteropServices;
using BaiCut.Core;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using Windows.Media.Core;

namespace BaiCut.Media.Windows;

/// Setup never creates a file. Each preview lives until the owning panel is
/// dismissed. Await its completion before acquiring the device for a take.
public static class DevicePreview
{
    internal static MediaSource? ColorSource(MediaCapture device)
    {
        var frames=device.FrameSources.Values;
        var source=frames.FirstOrDefault(x=>x.Info.SourceKind==MediaFrameSourceKind.Color &&
                          x.Info.MediaStreamType==MediaStreamType.VideoPreview)
            ?? frames.FirstOrDefault(x=>x.Info.SourceKind==MediaFrameSourceKind.Color &&
                          x.Info.MediaStreamType==MediaStreamType.VideoRecord);
        return source==null?null:MediaSource.CreateFromMediaFrameSource(source);
    }

    // Initialize from the UI apartment so Windows can surface its consent prompt.
    // The MediaPlayer consumes the native video source without a CPU frame copy.
    public static async Task Camera(string? id,Func<MediaSource,CancellationToken,Task> show,CancellationToken token,
        bool preferRate=false)
    {
        token.ThrowIfCancellationRequested();
        async Task<MediaCapture> Open(MediaCaptureSharingMode sharing)
        {
            var camera=new MediaCapture();
            try
            {
                var settings=new MediaCaptureInitializationSettings{
                    StreamingCaptureMode=StreamingCaptureMode.Video,SharingMode=sharing,
                    MemoryPreference=MediaCaptureMemoryPreference.Auto};
                if(!string.IsNullOrWhiteSpace(id))settings.VideoDeviceId=id;
                await camera.InitializeAsync(settings);
                return camera;
            }
            catch{camera.Dispose();throw;}
        }
        MediaCapture? controlled=null;
        if(preferRate)
        {
            try{controlled=await Open(MediaCaptureSharingMode.ExclusiveControl);}
            catch(Exception e) when(e is COMException or InvalidOperationException or NotSupportedException)
            {token.ThrowIfCancellationRequested();}
        }
        using var capture=controlled??await Open(MediaCaptureSharingMode.SharedReadOnly);
        using var lifetime=CancellationTokenSource.CreateLinkedTokenSource(token);
        void Failed(MediaCapture _,MediaCaptureFailedEventArgs e)
        {
            try{lifetime.Cancel();}catch(ObjectDisposedException){}
        }
        capture.Failed+=Failed;
        try
        {
            token.ThrowIfCancellationRequested();
            using var rate=controlled!=null?CameraRate.Acquire(capture.VideoDeviceController):null;
            using var source=ColorSource(capture)??throw new NotSupportedException("设备没有可用的彩色视频流。");
            await show(source,lifetime.Token);
        }
        finally {capture.Failed-=Failed;}
    }

    // Keep endpoint acquisition and disposal (which may wait for the audio
    // thread) away from UI, and retain only one normalized level per callback.
    public static Task Microphone(string? id,Action<float> publish,CancellationToken token)=>Task.Run(async ()=>
    {
        token.ThrowIfCancellationRequested();
        using var devices=new MMDeviceEnumerator();
        using var endpoint=string.IsNullOrEmpty(id)?
            devices.GetDefaultAudioEndpoint(DataFlow.Capture,Role.Console):
            PrompterAudio.Find(devices,id)??throw new NotSupportedException("未找到所选录音设备。");
        using var tap=new WasapiCapture(endpoint,true,40){WaveFormat=new WaveFormat(48000,16,2)};
        var done=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        tap.DataAvailable+=(_,e)=>
        {
            if(!token.IsCancellationRequested && e.BytesRecorded>0)
                publish(InputWave.Sample(MemoryMarshal.Cast<byte,short>(e.Buffer.AsSpan(0,e.BytesRecorded))));
        };
        tap.RecordingStopped+=(_,_)=>done.TrySetResult();
        token.ThrowIfCancellationRequested();
        tap.StartRecording();
        try {await done.Task.WaitAsync(token).ConfigureAwait(false);}
        finally {tap.StopRecording();}
    },token);
}

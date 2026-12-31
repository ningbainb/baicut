using System.Diagnostics;
using BaiCut.Media.Windows;
using Windows.Media.Playback;

namespace BaiCut.Probe;

// Deliberately separate from every automated and synthetic check. A person
// must opt in to each live device run. No recording, frame copies or speech.
internal static class InputChecks
{
    public static int Run(string device)
    {
        using var context=new ApplicationContext();
        int result=1;
        Application.Idle+=Start;
        Application.Run(context);
        return result;

        async void Start(object? sender,EventArgs e)
        {
            Application.Idle-=Start;
            try{result=await Verify(device=="camera")?0:1;}
            catch(Exception error){Console.WriteLine($"{device} failed: {error.GetType().Name} 0x{error.HResult:X8}");}
            finally{context.ExitThread();}
        }
    }

    private static async Task<bool> Verify(bool camera)
    {
        int callbacks=0;
        uint width=0,height=0;
        var time=Stopwatch.StartNew();
        using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(3));
        try
        {
            if(camera)
            {
                await DevicePreview.Camera(null,async (source,token)=>
                {
                    using var player=new MediaPlayer{AutoPlay=false,IsMuted=true,RealTimePlayback=true,IsVideoFrameServerEnabled=true};
                    player.CommandManager.IsEnabled=false;
                    player.VideoFrameAvailable+=(_,_)=>Interlocked.Increment(ref callbacks);
                    var failure=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    player.MediaFailed+=(_,_)=>failure.TrySetResult();
                    try
                    {
                        player.Source=source;
                        player.Play();
                        await failure.Task.WaitAsync(token);
                    }
                    finally
                    {
                        width=player.PlaybackSession.NaturalVideoWidth;
                        height=player.PlaybackSession.NaturalVideoHeight;
                        player.Pause();
                        player.Source=null;
                    }
                },limit.Token);
            }
            else
                await DevicePreview.Microphone(null,value=>
                {
                    if(float.IsFinite(value) && value is >=0 and <=1)Interlocked.Increment(ref callbacks);
                },limit.Token);
        }
        catch(OperationCanceledException) when(limit.IsCancellationRequested){}
        int count=Volatile.Read(ref callbacks);
        long released=time.ElapsedMilliseconds;
        await Task.Delay(135);
        bool quiet=count==Volatile.Read(ref callbacks);
        Console.WriteLine($"Input={(camera?"camera":"microphone")} size={width}x{height} callbacks={count} " +
            $"disposedAfterMs={released} noLateCallbacks={quiet}");
        return quiet && count>0 && (!camera || width>0 && height>0);
    }
}

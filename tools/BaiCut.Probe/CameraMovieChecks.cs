using System.Runtime.InteropServices.WindowsRuntime;
using BaiCut.Media.Windows;
using Windows.Graphics.Imaging;

namespace BaiCut.Probe;

// The only inputs are an in-memory two-color bitmap and generated PCM.
// This exercises the production camera writer without opening a device.
internal static class CameraMovieChecks
{
    public static async Task<int> Run(string folder)
    {
        Directory.CreateDirectory(folder);
        string path=Path.Combine(folder,"camera.mov");
        using(File.Open(path,FileMode.CreateNew,FileAccess.Write)){}
        string? warning=null;
        var setup=new RecordingOptions(folder,30,720,false){
            TestSignal=static(start,pcm)=>{
                for(int i=0;i<pcm.Length;i+=2)
                    pcm[i]=pcm[i+1]=(short)(8000*Math.Sin((start+i/2)*Math.Tau*440/48000));
            }};
        await using var source=await ProductionCapture.CameraPipe.Open(path,1280,720,true,setup,s=>warning=s);
        using var bitmap=new SoftwareBitmap(BitmapPixelFormat.Bgra8,1280,720,BitmapAlphaMode.Ignore);
        byte[] color=new byte[1280*720*4];
        for(int i=0;i<color.Length;i+=4)
        {
            color[i%5120<2560?i:i+2]=225;
            color[i+3]=255;
        }
        var pixels=color.AsBuffer();
        long start=RecordingSession.Now,paused=0;
        for(int i=0;i<60;i++)
        {
            long at=start+i*TimeSpan.TicksPerSecond/30;
            if(i==30)
            {
                source.Pause(true,at);
                if(source.Send(bitmap,at+450000))throw new InvalidOperationException("Paused frame accepted");
                paused=5000000;source.Pause(false,at+paused);
            }
            color[1]=(byte)(i*3);bitmap.CopyFromBuffer(pixels);
            if(!source.Send(bitmap,at+paused))throw new InvalidOperationException($"Backpressure on {i}");
            await Task.Delay(28);
        }
        await source.Finish(start+paused+20000000);
        if(warning!=null||source.Written!=60||source.Dropped!=0)throw new InvalidDataException(warning??"Frame count mismatch");
        var named=TakeArchive.NameCamera(path,"Camera ProRes");
        if(!named.EndsWith(".mov",StringComparison.Ordinal))throw new InvalidDataException("Renamed MOV as MP4");
        var video=await VideoAsset.Load(named);
        if(!video.HasAudio||video.Width!=1280||Math.Abs(video.Duration-180000)>3000)throw new InvalidDataException("Bad MOV clock");
        Console.WriteLine($"ProRes {source.Written} frames. Pause removed. {video.Width}x{video.Height}, audio {video.HasAudio}, ticks {video.Duration}.");
        return 0;
    }
}

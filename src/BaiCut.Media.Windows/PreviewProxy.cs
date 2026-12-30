using BaiCut.Core;
using System.Diagnostics;
using Windows.Media.Editing;
using Windows.Storage;

namespace BaiCut.Media.Windows;

// Short GOP editing copy for UHD, local-only. VideoAsset in the project and
// the exporter always refers to the full resolution file.
public static class PreviewProxy
{
    public static bool Eligible(VideoAsset source) => ClipRenderer.Tool!=null &&
        LocalFrames.CanRead(source) && (long)source.Width*source.Height>2560*1440 &&
        source.Duration<=90000L*15*60 && source.Fps is >= 1 and <= 120 &&
        Path.IsPathFullyQualified(source.Path) && !source.Path.StartsWith(@"\\",StringComparison.Ordinal);

    public static async Task<VideoAsset?> BuildAsync(VideoAsset source,CancellationToken token)
    {
        if(!Eligible(source))return null;
        token.ThrowIfCancellationRequested();
        // Verify the source decoder's format, orientation and aperture before
        // accepting an auxiliary timeline. Do not silently rotate an input.
        using(var check=new LocalFrames(source)){}
        var size=CaptureSize.FromSource(source.Width,source.Height,720);
        string file=Path.Combine(Path.GetTempPath(),"BaiCut-preview-"+Guid.NewGuid().ToString("N")+".mp4");
        bool keep=false;
        try
        {
            if(new DriveInfo(Path.GetPathRoot(file)!).AvailableFreeSpace<1536L*1024*1024)return null;
            var start=new ProcessStartInfo(ClipRenderer.Tool!)
            {
                UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden
            };
            // Bound codec workers and output size. Pass through timestamps,
            // do not synthesize a new frame clock or re-encode audio.
            bool recording=CaptureActivity.Active;
            string workers=recording?"1":"2";
            string[] args=["-nostdin","-hide_banner","-loglevel","error","-n","-protocol_whitelist","file",
                "-threads",workers,"-filter_threads",workers,"-f","mov","-i",source.Path,
                "-map","0:v:0","-map","0:a?","-map_metadata","-1","-map_chapters","-1",
                "-vf",$"scale={size.Width}:{size.Height}:flags=fast_bilinear","-fps_mode","passthrough",
                "-c:v","libx264","-threads",recording?"1":"3","-preset","ultrafast","-crf","21","-g","6","-bf","0",
                "-refs","1","-pix_fmt","yuv420p","-c:a","copy","-fs","536870912",file];
            foreach(var arg in args) start.ArgumentList.Add(arg);
            using var process=Process.Start(start) ?? throw new IOException("预览副本未启动");
            try { process.PriorityClass=ProcessPriorityClass.BelowNormal; } catch(Exception) { }
            using var stop=token.Register(()=>
            {
                try { if(!process.HasExited)process.Kill(); } catch(Exception) { }
            });
            await process.WaitForExitAsync().ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if(process.ExitCode!=0 || !File.Exists(file) || new FileInfo(file).Length>=536870912)return null;
            var media=await MediaClip.CreateFromFileAsync(await StorageFile.GetFileFromPathAsync(file));
            var result=VideoAsset.ForPreview(source,file,media);
            if(result.Width!=size.Width || result.Height!=size.Height || result.HasAudio!=source.HasAudio ||
                Math.Abs(result.Fps-source.Fps)>.05 || result.Duration!=source.Duration)return null;
            token.ThrowIfCancellationRequested();
            keep=true;
            return result;
        }
        finally {if(!keep)await RemoveAsync(file);}
    }

    public static async Task RemoveAsync(string path)
    {
        if(!string.Equals(Path.GetDirectoryName(path),Path.TrimEndingDirectorySeparator(Path.GetTempPath()),
            StringComparison.OrdinalIgnoreCase) || !Path.GetFileName(path).StartsWith("BaiCut-preview-",StringComparison.Ordinal))return;
        for(int i=0;i<6;i++)
        {
            try {File.Delete(path);return;}
            catch(IOException) {await Task.Delay(300*(i+1));}
            catch(UnauthorizedAccessException){return;}
        }
    }
}

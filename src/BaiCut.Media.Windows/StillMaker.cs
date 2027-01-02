using BaiCut.Core;
using Windows.Graphics.Imaging;
using Windows.Media.Editing;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;
using Windows.Storage.Streams;

namespace BaiCut.Media.Windows;

public static class StillMaker
{
    public static async Task<VideoAsset> MakeAsync(string path,string folder,CancellationToken token)
    {
        var source=await StorageFile.GetFileFromPathAsync(path);
        int w,h;
        using(var data=await source.OpenReadAsync())
        {
            var reader=await BitmapDecoder.CreateAsync(data);
            if(reader.PixelWidth==0||reader.PixelHeight==0||(long)reader.PixelWidth*reader.PixelHeight>64000000)
                throw new InvalidDataException("请选择 6400 万像素以内的图片。");
            w=(int)reader.OrientedPixelWidth;h=(int)reader.OrientedPixelHeight;
        }
        // Short, low-frame-rate visual source. The editor's clock and export
        // rate are independent. Preserve up to 4K pixels for zoomed details.
        double factor=Math.Min(1,Math.Min(3840d/Math.Max(w,h),2160d/Math.Min(w,h)));
        int width=Math.Max(64,(int)Math.Round(w*factor/2)*2),height=Math.Max(64,(int)Math.Round(h*factor/2)*2);
        Directory.CreateDirectory(folder);
        var dir=await StorageFolder.GetFolderFromPathAsync(folder);
        var file=await dir.CreateFileAsync("图片-"+Guid.NewGuid().ToString("N")+".mp4",CreationCollisionOption.FailIfExists);
        bool success=false;
        try
        {
            token.ThrowIfCancellationRequested();
            var comp=new MediaComposition();
            comp.Clips.Add(await MediaClip.CreateFromImageFileAsync(source,TimeSpan.FromSeconds(4)));
            var profile=MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD1080p);
            profile.Audio=null;profile.Video.Width=(uint)width;profile.Video.Height=(uint)height;
            profile.Video.FrameRate.Numerator=5;profile.Video.FrameRate.Denominator=1;
            profile.Video.Bitrate=(uint)Math.Clamp(width*height*2,1200000,16000000);
            var result=await comp.RenderToFileAsync(file,MediaTrimmingPreference.Precise,profile).AsTask(token);
            if(result!=TranscodeFailureReason.None)throw new InvalidOperationException("系统无法把这张图片加入主轨。"+result);
            token.ThrowIfCancellationRequested();
            var asset=await VideoAsset.Load(file.Path);
            success=true;
            return asset;
        }
        finally{if(!success)try{File.Delete(file.Path);}catch(IOException){ }}
    }
}

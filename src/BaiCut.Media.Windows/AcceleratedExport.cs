using BaiCut.Core;
using Vortice.MediaFoundation;
using Windows.Media.Editing;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;
using static Vortice.MediaFoundation.MediaFactory;
using Keys=Vortice.MediaFoundation.MediaTypeAttributeKeys;

namespace BaiCut.Media.Windows;

public static partial class EditorMedia
{
    private static bool MatchesOriginal(VideoAsset source,CaptureSize size,ExportSettings request)
    {
        if(source.Width!=size.Width || source.Height!=size.Height || Math.Abs(source.Fps-request.Fps)>.0001 ||
            !Path.GetExtension(source.Path).Equals(".mp4",StringComparison.OrdinalIgnoreCase))return false;
        MFStartup().CheckError();
        try
        {
            using var reader=MFCreateSourceReaderFromURL(source.Path,null);
            bool video=false,audio=false;
            // Never copy extra tracks (hidden audio, subtitles or timed metadata).
            for(int i=0;i<3;i++)
            {
                IMFMediaType type;
                try{type=reader.GetNativeMediaType((SourceReaderIndex)i,0);}
                catch(SharpGen.Runtime.SharpGenException e) when(e.ResultCode.Code==unchecked((int)0xC00D36B3))
                {return video && audio==source.HasAudio;}
                using(type)
                {
                    var major=type.GetGUID(Keys.MajorType);
                    var subtype=type.GetGUID(Keys.Subtype);
                    if(major==MediaTypeGuids.Video && !video)
                    {
                        if(request.Codec==ExportCodec.Hevc?!LocalFrames.IsHevc(subtype):subtype!=VideoFormatGuids.H264)return false;
                        if(type.GetUInt32(Keys.VideoRotation,out uint rotation).Success && rotation!=0)return false;
                        if(type.GetUInt64(Keys.PixelAspectRatio,out ulong ratio).Success && (uint)ratio!=(uint)(ratio>>32))return false;
                        video=true;
                    }
                    else if(major==MediaTypeGuids.Audio && !audio && subtype==AudioFormatGuids.Aac)audio=true;
                    else return false;
                }
            }
            return false;
        }
        catch(SharpGen.Runtime.SharpGenException){return false;}
        finally{MFShutdown().CheckError();}
    }

    private static async Task<bool> Accelerate(MediaComposition composition,MediaEncodingProfile format,
        string tmp,EditSnapshot edit,VideoAsset source,IProgress<double>? progress,CancellationToken token,
        IProgress<string>? status)
    {
        bool created=false,complete=false;
        try
        {
            using(File.Open(tmp,FileMode.CreateNew)){created=true;}
            var target=await StorageFile.GetFileFromPathAsync(tmp);
            var transcoder=new MediaTranscoder{HardwareAccelerationEnabled=true,AlwaysReencode=true};
            // File trimming can leave a full extra AAC packet. For audio, keep
            // the sample clock of MediaComposition, including at the last cut.
            bool single=!source.HasAudio && edit.Clips.Count==1 && ExportPlan.Clean(edit);
            status?.Report(single?"硬件优先 · 单片转码":"硬件优先 · 时间线合成");
            PrepareTranscodeResult prepared;
            using (var stream=single?null:await target.OpenAsync(global::Windows.Storage.FileAccessMode.ReadWrite))
            {
                if(single)
                {
                    var clip=edit.Clips[0];
                    transcoder.TrimStartTime=EditSession.Time(clip.Start);
                    transcoder.TrimStopTime=EditSession.Time(clip.Start+clip.Length);
                    var input=await StorageFile.GetFileFromPathAsync(source.Path);
                    prepared=await transcoder.PrepareFileTranscodeAsync(input,target,format).AsTask(token);
                }
                else
                {
                    var input=composition.GenerateMediaStreamSource(format);
                    prepared=await transcoder.PrepareMediaStreamSourceTranscodeAsync(input,stream!,format).AsTask(token);
                }
                if(!prepared.CanTranscode)return false;
                await prepared.TranscodeAsync().AsTask(token,progress);
                if(stream!=null)await stream.FlushAsync().AsTask(token);
            }
            token.ThrowIfCancellationRequested();
            if (new FileInfo(tmp).Length <= 256) return false;
            // Re-open the muxed result, after the encoder releases the stream.
            // Drivers can signal success despite missing audio or a short tail.
            var result = await MediaEncodingProfile.CreateFromFileAsync(target).AsTask(token);
            var video = result.Video;
            if (video == null || video.Width != format.Video.Width || video.Height != format.Video.Height ||
                (result.Audio == null) != (format.Audio == null)) return false;
            var properties = await target.Properties.GetVideoPropertiesAsync().AsTask(token);
            var tolerance = Math.Max(.045, 1.5 / format.Video.FrameRate.Numerator);
            complete = properties.Duration > TimeSpan.Zero &&
                Math.Abs((properties.Duration - EditSession.Time(edit.Duration)).TotalSeconds) <= tolerance;
            return complete;
        }
        catch(Exception e)when(!token.IsCancellationRequested &&
            e is not (IOException or UnauthorizedAccessException or OutOfMemoryException or OperationCanceledException))
        {return false;}
        finally{if(created && !complete)File.Delete(tmp);}
    }
}

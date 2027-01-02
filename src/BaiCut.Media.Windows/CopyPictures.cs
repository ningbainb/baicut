using System.Runtime.InteropServices;
using BaiCut.Core;
using Vortice.MediaFoundation;
using Windows.Media.MediaProperties;
using StorageFile = Windows.Storage.StorageFile;
using static Vortice.MediaFoundation.MediaFactory;
using Keys = Vortice.MediaFoundation.MediaTypeAttributeKeys;

namespace BaiCut.Media.Windows;

public static partial class EditorMedia
{
    // Only the picture stream can pass through unchanged. Sound is rebuilt
    // on the same 48 kHz timeline as composited export. No preroll, original
    // container, extra audio, subtitle or data track is copied to the output.
    private static async Task<bool> CopyPictures(EditSnapshot edit,IReadOnlyDictionary<Guid,VideoAsset> files,
        IReadOnlyDictionary<Guid,StudioTrack>? tracks,VideoAsset source,CaptureSize size,ExportSettings request,
        string tmp,IProgress<double>? progress,IProgress<string>? status,CancellationToken token)
    {
        if(request.Fps is not (30 or 60) || source.Width!=size.Width || source.Height!=size.Height ||
            Math.Abs(source.Fps-request.Fps)>.0001 || !ExportPlan.SamePictures(edit,source.Id) ||
            !Path.GetExtension(source.Path).Equals(".mp4",StringComparison.OrdinalIgnoreCase))return false;
        bool created=false,complete=false;
        try
        {
            bool audio=false;
            bool done=await Task.Run(()=>
            {
                token.ThrowIfCancellationRequested();
                using var input=Mp4PacketSource.Open(source);
                if(input==null || input.Table.Hevc!=(request.Codec==ExportCodec.Hevc) ||
                   input.Table.PacketCuts(edit,request.Fps) is not { } ranges)return false;
                var plan=ExportMixer.Prepare(edit,files,tracks??new Dictionary<Guid,StudioTrack>(),null);
                audio=plan.Length>0;
                var grid=new ExportGrid(edit.Duration,request.Fps);
                MFStartup().CheckError();
                try
                {
                    using var reader=MFCreateSourceReaderFromURL(source.Path,null);
                    using var native=reader.GetNativeMediaType(SourceReaderIndex.FirstVideoStream,0);
                    var subtype=native.GetGUID(Keys.Subtype);
                    if((input.Table.Hevc ? !LocalFrames.IsHevc(subtype) : subtype!=VideoFormatGuids.H264) ||
                       native.GetUInt32(Keys.VideoRotation,out uint angle).Success && angle!=0 ||
                       native.GetUInt64(Keys.PixelAspectRatio,out ulong ratio).Success && (uint)ratio!=(uint)(ratio>>32) ||
                       native.GetUInt32(Keys.TransferFunction,out uint transfer).Success && transfer>=15)return false;
                    using var file=MFCreateFile(FileAccessMode.MfAccessModeReadwrite,FileOpenMode.MfOpenModeFailIfExist,
                        FileFlags.None,tmp);
                    created=true;
                    using var writer=MFCreateSinkWriterFromURL(tmp,file,null);
                    int videoStream=writer.AddStream(native);
                    writer.SetInputMediaType(videoStream,native,null);
                    int audioStream=audio?SessionAudio.AddStream(writer,true):-1;
                    using var mixer=new ExportMixer(plan,token);
                    Action<IMFSample> sound=sample=>writer.WriteSample(audioStream,sample);
                    writer.BeginWriting();
                    status?.Report(audio?"原画快剪 · 仅重混音频":"原画快剪 · 视频免重编码");
                    long index=0,reportAt=0;
                    foreach(var (first,count) in ranges)
                    {
                        for(int i=first;i<first+count;i++)
                        {
                            token.ThrowIfCancellationRequested();
                            bool sync=input.Table.IsSync(i);
                            var bytes=input.MuxPacket(i,sync);
                            using var buffer=MFCreateMemoryBuffer(bytes.Count);
                            buffer.Lock(out var dest,out _,out _);
                            try {Marshal.Copy(bytes.Array!,bytes.Offset,dest,bytes.Count);}
                            finally {buffer.Unlock();}
                            buffer.CurrentLength=bytes.Count;
                            using var sample=MFCreateSample();
                            sample.AddBuffer(buffer);
                            var frame=grid.At(index++);
                            sample.SampleTime=EditSession.Time(frame.Start).Ticks;
                            sample.SampleDuration=EditSession.Time(frame.End).Ticks-sample.SampleTime;
                            if(sync)sample.Set(SampleAttributeKeys.CleanPoint,1u).CheckError();
                            writer.WriteSample(videoStream,sample);
                            if(audio)mixer.Through(frame.End,sound,token);
                            if(Environment.TickCount64>=reportAt)
                            {
                                progress?.Report(index*99d/grid.Frames);
                                reportAt=Environment.TickCount64+100;
                            }
                        }
                    }
                    if(index!=grid.Frames)return false;
                    writer.Finalize();
                    return true;
                }
                finally {MFShutdown().CheckError();}
            },token).ConfigureAwait(false);
            if(!done)return false;
            token.ThrowIfCancellationRequested();
            var output=await StorageFile.GetFileFromPathAsync(tmp);
            var profile=await MediaEncodingProfile.CreateFromFileAsync(output).AsTask(token);
            var data=await output.Properties.GetVideoPropertiesAsync().AsTask(token);
            var video=profile.Video;
            if(video==null || video.Width!=size.Width || video.Height!=size.Height ||
               (profile.Audio!=null)!=audio || video.FrameRate.Denominator==0 ||
               Math.Abs((double)video.FrameRate.Numerator/video.FrameRate.Denominator-request.Fps)>.01 ||
               Math.Abs((data.Duration-EditSession.Time(edit.Duration)).TotalSeconds)>.045)
                throw new InvalidDataException("Unexpected packet export track format or duration.");
            progress?.Report(100);
            return complete=true;
        }
        catch(Exception error) when(!token.IsCancellationRequested &&
            error is not (OperationCanceledException or OutOfMemoryException))
        {
            ExportTrace?.Invoke("Packet export fallback: "+error.Message);
            return false;
        }
        finally {if(created && !complete && File.Exists(tmp))File.Delete(tmp);}
    }
}

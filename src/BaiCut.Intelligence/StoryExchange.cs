using System.IO.Compression;
using System.Text.Json;
using BaiCut.Core;

namespace BaiCut.Intelligence;

// One rendered program, with editable cut ranges into that program. No path
// from the source library, hidden takes or original audio stems leave the app.
public static class StoryExchange
{
    public static async Task Bundle(EditSnapshot edit,string title,CaptureSize size,int fps,
        string rendered,string destination,CancellationToken token)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(fps);
        token.ThrowIfCancellationRequested();
        const string media="media/program.mp4";
        object Time(long ticks)=>new{OTIO_SCHEMA="RationalTime.1",value=ticks*(double)fps/FrameSchedule.TicksPerSecond,rate=fps};
        object Range(long start,long length)=>new{OTIO_SCHEMA="TimeRange.1",start_time=Time(start),duration=Time(length)};
        var reference=new{OTIO_SCHEMA="ExternalReference.1",target_url=media,available_range=Range(0,edit.Duration)};
        var cuts=edit.Clips.Select((clip,i)=>new
        {
            OTIO_SCHEMA="Clip.1",name=$"Cut {i+1:00}",source_range=Range(edit.At(i),clip.Length),media_reference=reference
        });
        var timeline=new
        {
            OTIO_SCHEMA="Timeline.1",name=title,metadata=new{jianying=new{canvas=new{width=size.Width,height=size.Height}}},
            tracks=new{OTIO_SCHEMA="Stack.1",children=new[]{new{OTIO_SCHEMA="Track.1",kind="Video",children=cuts}}}
        };
        var temp=destination+"."+Guid.NewGuid().ToString("N")+".partial";
        try
        {
            await using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,131072,true))
            {
                using var zip=new ZipArchive(file,ZipArchiveMode.Create,true);
                await using(var content=zip.CreateEntry("content.otio",CompressionLevel.Fastest).Open())
                    await JsonSerializer.SerializeAsync(content,timeline,cancellationToken:token).ConfigureAwait(false);
                await using var input=new FileStream(rendered,FileMode.Open,FileAccess.Read,FileShare.Read,131072,true);
                await using var output=zip.CreateEntry(media,CompressionLevel.NoCompression).Open();
                await input.CopyToAsync(output,131072,token).ConfigureAwait(false);
            }
            token.ThrowIfCancellationRequested();
            File.Move(temp,destination);
        }
        finally{if(File.Exists(temp))File.Delete(temp);}
    }

    public static Uri Handoff(string file)
    {
        if(!Path.IsPathFullyQualified(file)||!file.EndsWith(".otioz",StringComparison.OrdinalIgnoreCase)||!File.Exists(file))
            throw new ArgumentException("请先保存本机 OTIOZ。");
        // 'sence' is the spelling in the published featureEntry schema.
        string entry=JsonSerializer.Serialize(new{sence="main",feature="import_otio",feature_context=new{otioz_url=file}});
        return new("videocut://com.ies.videocut/uganchor/anchor_point/import_otio?featureEntry="+Uri.EscapeDataString(entry));
    }
}

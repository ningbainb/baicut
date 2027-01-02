using System.Security.Cryptography;
using System.Text.Json;

namespace BaiCut.Core;

// Absolute positions keep the phase of a moving camera, easing and captions
// intact across independent encodes. Only the video participates in the key.
public readonly record struct RenderSlice(long Start,long End,long First,long Frames,string Key)
{
    public const long Span=4*90000L;
    // Use exactly the encoder bitrate. Allow headroom for short GOPs and
    // per-file overhead, and avoid creating a partial cache larger than quota.
    public static uint Bitrate(uint width,uint height,uint fps)=>
        (uint)Math.Clamp((long)width*height*fps/9,1_500_000L,56_000_000L);
    public static long EstimatedBytes(CaptureSize size,int fps,long duration)=>
        checked((long)Math.Ceiling(Bitrate((uint)size.Width,(uint)size.Height,(uint)fps)*(duration/90000d)*1.12/8));
    public static bool WithinQuota(CaptureSize size,int fps,long duration,int limitGiB)=>
        EstimatedBytes(size,fps,duration)<=((long)Math.Clamp(limitGiB,1,64)<<30);

    public bool Overlaps(long start,long end)=>start<End&&end>Start;
    public static RenderSlice[] Plan(EditSnapshot edit,CaptureSize size,int fps,bool hevc,
        Func<Guid,string> fingerprint,CancellationToken stop=default)
    {
        var grid=new ExportGrid(edit.Duration,fps);
        int step=90000/fps;
        int count=checked((int)((grid.End-1)/Span+1));
        if(count>100_000)throw new NotSupportedException("时间线过长，使用常规导出。");
        var result=new RenderSlice[count];
        var cue=0;
        var ids=new Dictionary<Guid,string>();
        string FileKey(Guid id)=>ids.TryGetValue(id,out var v)?v:ids[id]=fingerprint(id);
        // A following spring can cross adjacent cuts from the same input.
        // It cannot affect an independent source later in the timeline.
        var spans=new string?[edit.Clips.Count];
        for(int first=0;first<edit.Clips.Count;first++)
        {
            stop.ThrowIfCancellationRequested();
            if(edit.Clips[first] is not {Pointer:not null} clip)continue;
            int end=first+1;
            while(end<edit.Clips.Count&&edit.Clips[end].SourceId==clip.SourceId&&edit.Clips[end].Pointer!=null)end++;
            if(end>first+1)
            {
                var motion=Hash(new{last=end==edit.Clips.Count,cuts=Enumerable.Range(first,end-first).Select(n=>{
                    var c=edit.Clips[n];return new{c.Start,c.Length,c.Pointer,c.Spatial};
                })});
                Array.Fill(spans,motion,first,end-first);
            }
            first=end-1;
        }
        // Hash pictures once per active layer, including embedded artwork.
        // A static image can otherwise be serialized hundreds of times.
        var layerKeys=new Dictionary<LayerClip,string>(ReferenceEqualityComparer.Instance);
        string LayerKey(LayerClip layer)
        {
            if(layerKeys.TryGetValue(layer,out string? found))return found;
            return layerKeys[layer]=Hash(new{file=layer.Card==null?FileKey(layer.MediaId):"",layer=layer with{Volume=0}});
        }
        string fixedKey=Hash(new{revision=3,size,fps,hevc,edit.Look,keys=edit.Keys.Enabled?edit.Keys:default});
        for(int part=0;part<count;part++)
        {
            stop.ThrowIfCancellationRequested();
            long from=part*Span,to=Math.Min(grid.End,from+Span);
            int i=edit.Find(from),j=edit.Find(to-1);
            while(cue<edit.Dialogue.Cues.Count&&edit.Dialogue.Cues[cue].End<=from)cue++;
            int after=cue;
            while(after<edit.Dialogue.Cues.Count&&edit.Dialogue.Cues[after].Start<to)after++;
            var pictures=Enumerable.Range(i,j-i+1).Select(index=>{
                var c=edit.Clips[index];
                return new{at=edit.At(index),motion=spans[index],file=FileKey(c.SourceId),cut=c with{Id=Guid.Empty,Volume=1}};
            });
            var layers=edit.Layers.Where(l=>!l.AudioOnly&&l.Start<to&&l.Start+l.Length>from).Select(LayerKey);
            var captions=edit.Dialogue.Visible&&after>cue?new{
                edit.Dialogue.Style,lines=Enumerable.Range(cue,after-cue).Select(n=>edit.Dialogue.Cues[n])}:null;
            string key=Hash(new{from,to,fixedKey,pictures,layers,captions});
            result[part]=new(from,to,from/step,(to-from-1)/step+1,key);
        }
        return result;
    }

    private static string Hash<T>(T input)=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(input)));
}

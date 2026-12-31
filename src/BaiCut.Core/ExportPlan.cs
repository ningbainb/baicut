namespace BaiCut.Core;

// Only identity edits can preserve the original file. Keep this positive and
// restrictive: a new decoration or effect must not silently disappear.
public static class ExportPlan
{
    public static bool Clean(EditSnapshot edit)=>
        edit.Look==default && edit.Layers.Count==0 && edit.Dialogue.Cues.Count==0 &&
        !edit.Sounds.Enabled && !edit.Keys.Enabled &&
        edit.Clips.All(c=>c.Volume==1 && c.Caption==null && c.Regions==null && c.Spatial==null &&
            c.Pointer==null && c.Finish==null && c.Inset==null);

    public static bool Identity(EditSnapshot edit,Guid source,long duration)
    {
        if(!Clean(edit) || edit.Duration!=duration)return false;
        long end=0;
        foreach(var clip in edit.Clips)
        {
            if(clip.SourceId!=source || clip.Start!=end)return false;
            end+=clip.Length;
        }
        return end==duration;
    }
}

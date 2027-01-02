namespace BaiCut.Core;

// Only identity edits can preserve the original file. Keep this positive and
// restrictive: a new decoration or effect must not silently disappear.
public static class ExportPlan
{
    // Keep this list positive. Any edit that paints a pixel or changes its
    // time must still go through the composited export path.
    private static bool PlainPictures(EditSnapshot edit)=>
        edit.Look==default && edit.Dialogue.Cues.Count==0 && !edit.Keys.Enabled &&
        edit.Clips.All(c=>c.Caption==null && c.Regions==null && c.Textures==null && c.Spatial==null &&
            c.Layout==null && c.Rotation==null && c.Pointer==null && c.Finish==null && c.Inset==null);

    public static bool SamePictures(EditSnapshot edit,Guid source)=>
        PlainPictures(edit) && !edit.Sounds.Enabled && edit.Clips.All(c=>c.SourceId==source) &&
        edit.Layers.All(l=>l.Card==null && l.MainStyle==null && l.Animation==null &&
            l.Kind is LayerType.Audio or LayerType.Narration or LayerType.Mic or LayerType.SystemSound);

    public static bool Clean(EditSnapshot edit)=>
        PlainPictures(edit) && !edit.Sounds.Adaptive && !edit.Sounds.Enabled && edit.Layers.Count==0 && edit.Clips.All(c=>c.Volume==1);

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

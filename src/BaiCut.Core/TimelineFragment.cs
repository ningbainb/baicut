namespace BaiCut.Core;

// A project-local clipboard holds edit metadata only. Its identity token does
// not keep an editor, media reader or undo history alive when a project closes.
public sealed class TimelineFragment
{
    internal readonly object Owner;
    internal readonly (long At,EditClip Clip)[] Main;
    internal readonly LayerClip[] Layers;
    internal readonly CaptionCue[] Cues;
    internal readonly KeyboardWindow[] Hints;
    public long Duration {get;}
    public int Count=>Main.Length+Layers.Length+Cues.Length;
    public bool HasMain=>Main.Length!=0;
    public bool HasCaptions=>Cues.Length!=0;

    internal TimelineFragment(object owner,EditSnapshot state,TimeSpan90 span,TimelineSelection? selection)
    {
        Owner=owner;
        Duration=span.Length;
        var main=new List<(long,EditClip)>();
        var keys=new List<KeyboardWindow>();
        int hint=0,lastHint=-1;
        for(int i=0;i<state.Clips.Count;i++)
        {
            var clip=state.Clips[i];
            if(selection!=null && !selection.Primary.Contains(clip.Id))continue;
            long start=state.At(i),end=start+clip.Length;
            main.Add((start-span.Start,clip));
            if(state.Keys.Edits is not {} windows)continue;
            while(hint<windows.Count && windows[hint].End<=start)hint++;
            for(int j=hint;j<windows.Count && windows[j].Start<end;j++)
            {
                var slice=windows[j] with {Start=Math.Max(start,windows[j].Start)-span.Start,
                    End=Math.Min(end,windows[j].End)-span.Start};
                if(lastHint==j && keys[^1].End==slice.Start)keys[^1]=keys[^1] with {End=slice.End};
                else keys.Add(slice);
                lastHint=j;
            }
        }
        Main=main.ToArray();
        Hints=keys.ToArray();
        Layers=state.Layers.Where(l=>selection==null || selection.Layers.Contains(l.Id))
            .Select(l=>l with {Start=l.Start-span.Start}).ToArray();
        Cues=state.Dialogue.Cues.Where(c=>selection==null || selection.Captions.Contains(c.Id))
            .Select(c=>c with {Start=c.Start-span.Start,End=c.End-span.Start}).ToArray();
    }
}

public sealed partial class EditSession
{
    private readonly object _pasteScope=new();

    public TimelineFragment? CopySelection(TimelineSelection selection) =>
        selection.Bounds(Current) is {} b ? new(_pasteScope,Current,b,selection) : null;

    public bool CutSelection(TimelineSelection selection,ref TimelineFragment? clipboard)
    {
        var fragment=CopySelection(selection);
        if(fragment==null || !DeleteSelection(selection))return false;
        clipboard=fragment;
        return true;
    }

    private IEnumerable<EditClip> Between(long begin,long end)
    {
        if(begin>=end)yield break;
        for(int i=Current.Find(begin);i<Current.Clips.Count && Current.At(i)<end;i++)
        {
            var clip=Current.Clips[i];
            long at=Current.At(i),lo=Math.Max(begin,at),hi=Math.Min(end,at+clip.Length);
            yield return clip with {Start=clip.Start+lo-at,Length=hi-lo};
        }
    }

    public EditSnapshot Range(TimeSpan90 interval)
    {
        var (a,b)=interval;
        if(a<0 || a>=b || b>Current.Duration)throw new ArgumentOutOfRangeException(nameof(interval));
        if(a==0 && b==Current.Duration)return Current;
        var layers=Current.Layers.Select(l=>l.Intersect(a,b)).OfType<LayerClip>();
        return new(_lengths,Between(a,b),Current.Look,layers,Current.Dialogue.Slice((a,b)),
            Current.Sounds,Current.Keys.Slice((a,b)));
    }

    public TimelineFragment CopyRange(TimeSpan90 interval) =>
        new(_pasteScope,Range(interval),new(0,interval.Length),null);

    // Exact manual cuts must not discard even a sub-frame remainder on either side.
    public bool DeleteRange(TimeSpan90 interval)
    {
        var (a,b)=interval;
        if(a<0 || a>=b || b>Current.Duration || b-a==Current.Duration)return false;
        int active=Current.Find(a);
        var clips=Between(0,a).ToList();
        foreach(var clip in Between(b,Current.Duration))
            clips.Add(clips.Count>0 && clips[^1].Id==clip.Id ? clip with {Id=Guid.NewGuid(),StoryId=clip.StoryId??clip.Id} : clip);
        return clips.Count<=10000 && Rearrange(clips,active,(0,a),(b,Current.Duration));
    }

    // Preserve selected offsets, including gaps in a non-contiguous primary
    // selection. Only actual inserted main clips ripple the receiving lanes.
    public bool Paste(TimelineFragment fragment,long at)
    {
        if(fragment.Owner!=_pasteScope || at<0 || at>Current.Duration || fragment.Count==0)return false;
        long added=fragment.Main.Sum(p=>p.Clip.Length);
        if(fragment.Duration>Current.Duration-at+added || Current.Clips.Count+fragment.Main.Length>10000 ||
            Current.Layers.Count+fragment.Layers.Length>2048 ||
            Current.Dialogue.Cues.Count+fragment.Cues.Length>10000)return false;
        var state=Current;
        int selected=Selected;
        try
        {
            if(fragment.HasMain)
            {
                var clips=new List<EditClip>();
                var used=new HashSet<Guid>();
                var spans=new List<(long,long)>();
                long cursor=0,output=0;
                void Fill(long until)
                {
                    if (until<=cursor)return;
                    spans.Add((cursor,until));
                    foreach(var c in Between(cursor,until))clips.Add(used.Add(c.Id)?c:c with {Id=Guid.NewGuid()});
                    output+=until-cursor;
                    cursor=until;
                }
                var shots=new Dictionary<Guid,Guid>();
                bool first=true;
                foreach(var (relative,clip) in fragment.Main)
                {
                    long gap=at+relative-output;
                    if(gap<0 || gap>Current.Duration-cursor)return false;
                    Fill(cursor+gap);
                    if(first){selected=clips.Count;first=false;}
                    Guid id=Guid.NewGuid(),group=clip.StoryId??clip.Id;
                    if(!shots.TryGetValue(group,out var shot))shots[group]=shot=id;
                    clips.Add(clip with {Id=id,StoryId=shot==id?null:shot});
                    spans.Add((-1,clip.Length));
                    output+=clip.Length;
                }
                Fill(Current.Duration);
                if(clips.Count>10000)return false;
                var draft=Fork();
                if(!draft.Rearrange(clips,selected,spans.ToArray()))return false;
                state=draft.Current;
            }
            if(state.Layers.Count+fragment.Layers.Length>2048 ||
                state.Dialogue.Cues.Count+fragment.Cues.Length>10000)return false;
            var layers=state.Layers.Concat(fragment.Layers.Select(l=>l with {
                Id=Guid.NewGuid(),Start=l.Start+at,SharedSource=l.Card==null?l.MediaId:null})).ToArray();
            if(layers.Select(l=>l.MediaId).Distinct().Count()>120)return false;
            var dialogue=state.Dialogue;
            if(fragment.HasCaptions)
            {
                var cues=dialogue.Cues.Concat(fragment.Cues.Select(c=>c with {
                    Id=Guid.NewGuid(),Start=c.Start+at,End=c.End+at})).OrderBy(c=>c.Start).ToArray();
                for(int i=1;i<cues.Length;i++) if(cues[i-1].End>cues[i].Start)return false;
                dialogue=new CaptionTrack(cues,dialogue.Style,dialogue.Visible);
            }
            var keys=state.Keys;
            if(fragment.Hints.Length>0 && keys.Edits!=null)
                keys=keys with {Edits=keys.Edits.Concat(fragment.Hints.Select(h=>h with {
                    Start=h.Start+at,End=h.End+at})).OrderBy(h=>h.Start).ToArray()};
            return Apply(state.Clips,selected,layers:layers,dialogue:dialogue,keys:keys);
        }
        catch(Exception e) when(e is InvalidDataException or ArgumentException or OverflowException){return false;}
    }
}

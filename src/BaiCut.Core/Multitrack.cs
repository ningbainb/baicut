namespace BaiCut.Core;

// Selections contain occurrence IDs. Two cuts using the same file are independent.
public sealed class TimelineSelection
{
    public HashSet<Guid> Primary { get; } = [];
    public HashSet<Guid> Layers { get; } = [];
    public HashSet<Guid> Captions { get; } = [];
    public int Count => Primary.Count + Layers.Count + Captions.Count;

    public void Clear() { Primary.Clear(); Layers.Clear(); Captions.Clear(); }

    public TimeSpan90? Bounds(EditSnapshot state)
    {
        long first=long.MaxValue, last=0;
        int seen=0;
        void Include(long start,long end)
        {
            first=Math.Min(first,start);
            last=Math.Max(last,end);
            seen++;
        }
        if(Primary.Count>0)
            for(int i=0;i<state.Clips.Count;i++)
                if(Primary.Contains(state.Clips[i].Id))Include(state.At(i),state.At(i)+state.Clips[i].Length);
        if(Layers.Count>0)
            foreach(var layer in state.Layers)
                if(Layers.Contains(layer.Id))Include(layer.Start,layer.Start+layer.Length);
        if(Captions.Count>0)
            foreach(var cue in state.Dialogue.Cues)
                if(Captions.Contains(cue.Id))Include(cue.Start,cue.End);
        return seen==Count && seen>0 && last<=state.Duration ? new(first,last) : null;
    }
}

// The destination track has its own presentation. Remember the other role's
// values without storing another file, a recursive clip or an absolute path.
public sealed record InsetPlacement(int Scale, int Left, int Top, int Opacity, VideoFraming? Framing)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PortraitStyle? Portrait { get; init; }
    internal void Validate()
    {
        Portrait?.Validate();
        if(Scale is <5 or >100 || Left is <0 or >100 || Top is <0 or >100 || Opacity is <0 or >100 ||
           Framing is { } f && (f.Zoom is <100 or >400 || f.X is <0 or >100 || f.Y is <0 or >100))
            throw new InvalidDataException("原画中画的位置或取景无效。");
    }
}

public sealed record MainTrackStyle(ClipText? Title,PointerLook? Pointer,SpatialShot[]? Spatial,LensFinish? Finish)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ClipLayout? Layout {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public LensRange[]? Textures {get;init;}
    internal void Validate()
    {
        Layout?.Validate();LensRange.Validate(Textures);
        if(Title is { } text && (text.Value is not {Length:>0 and <=120} || text.Placement is <0 or >2 ||
            text.Color is <0 or >3 || text.Size is <0 or >2 || !Enum.IsDefined(text.Face)))
            throw new InvalidDataException("原主轨标题无效。");
        Pointer?.Validate();
        SpatialShot.Validate(Spatial);
        Finish?.Validate();
    }
}

public sealed partial class EditSession
{
    // Group movement is on the output clock. Selected clips retain their
    // gaps and their source positions. Fill the holes with the remaining
    // primary sequence in its original order. Unselected lanes stay put.
    public bool MoveSelection(TimelineSelection selection,long delta)
    {
        if(delta==0 || selection.Bounds(Current) is not { } bounds ||
            delta < -bounds.Start || delta > Current.Duration-bounds.End) return false;
        var cues=Current.Dialogue;
        if(selection.Captions.Count>0)
        {
            var shifted=cues.Cues.Select(c=>selection.Captions.Contains(c.Id)
                ? c with { Start=c.Start+delta,End=c.End+delta } : c).OrderBy(c=>c.Start).ToArray();
            for(int i=1;i<shifted.Length;i++)if(shifted[i].Start<shifted[i-1].End)return false;
            cues=new CaptionTrack(shifted,cues.Style,cues.Visible);
        }
        var layers=Current.Layers.Select(l=>selection.Layers.Contains(l.Id) ? l with { Start=l.Start+delta } : l);
        if(selection.Primary.Count==0)return Apply(Current.Clips,Selected,layers:layers,dialogue:cues);
        var others=Current.Clips.Where(c=>!selection.Primary.Contains(c.Id)).ToArray();
        int next=0,active=-1;
        long offset=0,output=0;
        var clips=new List<EditClip>();
        void Fill(long to)
        {
            while(output<to)
            {
                var clip=others[next];
                long length=Math.Min(to-output,clip.Length-offset);
                clips.Add(clip with { Id=offset==0 ? clip.Id : Guid.NewGuid(), Start=clip.Start+offset,Length=length });
                output+=length;
                offset+=length;
                if(offset==clip.Length){ next++; offset=0; }
            }
        }
        for(int i=0;i<Current.Clips.Count;i++)
        {
            var clip=Current.Clips[i];
            if(!selection.Primary.Contains(clip.Id))continue;
            Fill(Current.At(i)+delta);
            if(active<0 || i==Selected)active=clips.Count;
            clips.Add(clip);
            output+=clip.Length;
        }
        Fill(Current.Duration);
        return clips.Count<=10000 && Apply(clips,active,layers:layers,dialogue:cues);
    }

    public bool DeleteSelection(TimelineSelection selection)
    {
        if(selection.Bounds(Current)==null || selection.Primary.Count==Current.Clips.Count)return false;
        var layers=Current.Layers.Where(l=>!selection.Layers.Contains(l.Id));
        var cues=Current.Dialogue;
        if(selection.Captions.Count!=0)cues=new CaptionTrack(cues.Cues.Where(c=>!selection.Captions.Contains(c.Id)),cues.Style,cues.Visible);
        if(selection.Primary.Count==0)return Apply(Current.Clips,Selected,layers:layers,dialogue:cues);
        var clips=new List<EditClip>();
        var spans=new List<(long Begin,long End)>();
        long start=0;
        int selected=0;
        for(int i=0;i<Current.Clips.Count;i++)
        {
            var clip=Current.Clips[i];
            if(selection.Primary.Contains(clip.Id))
            {
                if(start<Current.At(i))spans.Add((start,Current.At(i)));
                start=Current.At(i)+clip.Length;
            }
            else
            {
                clips.Add(clip);
                if(i<Selected)selected++;
            }
        }
        if(start<Current.Duration)spans.Add((start,Current.Duration));
        return RippleFrom(clips,Math.Min(selected,clips.Count-1),layers,null,cues,spans.ToArray());
    }

    public static bool CanLower(EditClip clip) => clip.Regions is not {Length:>0};

    private static LayerClip Inset(EditClip clip,Guid media,long start,bool copy,InsetPlacement? placement=null)
    {
        var box=placement??clip.Inset;
        var style=clip.Caption!=null || clip.Pointer!=null || clip.Spatial!=null || clip.Finish!=null || clip.Layout!=null || clip.Textures!=null
            ? new MainTrackStyle(clip.Caption,clip.Pointer,clip.Spatial,clip.Finish){Layout=clip.Layout,Textures=clip.Textures} : null;
        return new LayerClip(copy?Guid.NewGuid():clip.Id,LayerType.Video,start,clip.Length,
            clip.Start,copy ? 0 : clip.Volume,box?.Scale??28,box?.Left??94,box?.Top??92,box?.Opacity??100)
        { SharedSource=media,Framing=box?.Framing,Portrait=box?.Portrait,MainStyle=style,Rotation=clip.Rotation };
    }

    private static InsetPlacement Box(LayerClip layer) =>
        new(layer.Scale,layer.Left,layer.Top,layer.Opacity,layer.Framing){Portrait=layer.Portrait};

    private static EditClip Promote(LayerClip layer,Guid source) =>
        new(layer.Id,source,layer.Offset,layer.Length,layer.Volume,layer.MainStyle?.Title)
        {
            Pointer=layer.MainStyle?.Pointer, Spatial=layer.MainStyle?.Spatial,
            Finish=layer.MainStyle?.Finish, Inset=Box(layer),Rotation=layer.Rotation,
            Layout=layer.MainStyle?.Layout,Textures=layer.MainStyle?.Textures
        };

    // Like DogSC's VisualTrackTransfer, copying keeps duration and mutes
    // the copy. A move closes the hole before placing the complete inset.
    public bool ToOverlay(Guid cutId,Guid media,long requested,bool copy)
    {
        int index=Current.Clips.ToList().FindIndex(c=>c.Id==cutId);
        if(index<0 || media==Guid.Empty || Current.Layers.Count>=2048 ||
            Current.Layers.Any(l=>l.Id==cutId || l.MediaId==media && l.Kind!=LayerType.Video))return false;
        var cut=Current.Clips[index];
        long at=Current.At(index),room=Current.Duration-(copy?0:cut.Length);
        if(!CanLower(cut) || room<cut.Length)return false;
        var overlay=Inset(cut,media,copy?at:Math.Clamp(requested,0,room-cut.Length),copy);
        if(copy)
        {
            var layers=Current.Layers.Append(overlay).ToArray();
            return layers.Select(l=>l.MediaId).Distinct().Count()<=120 && Apply(Current.Clips,index,layers:layers);
        }
        var clips=Current.Clips.ToList();
        clips.RemoveAt(index);
        return Ripple(clips,Math.Min(index,clips.Count-1),Current.Layers,overlay,(0,at),(at+cut.Length,Current.Duration));
    }

    private bool AcceptVideo(Guid id,Guid source,long length,out LayerClip layer)
    {
        layer=Current.Layers.FirstOrDefault(x=>x.Id==id && x.Kind==LayerType.Video)!;
        if(layer==null || source==Guid.Empty || layer.Offset+layer.Length>length ||
            Current.Clips.Any(x=>x.Id==id) || (_lengths.TryGetValue(source,out long known) && length!=known))
            return false;
        return true;
    }

    public bool ToPrimary(Guid layerId,Guid source,long sourceLength,long time)
    {
        if(!AcceptVideo(layerId,source,sourceLength,out var layer) || time<0 || time>Current.Duration ||
            Current.Duration>long.MaxValue-layer.Length)return false;
        int index=Current.Find(time);
        var clips=Current.Clips.ToList();
        var split=clips[index];
        long left=time-Current.At(index);
        if(left>0)
        {
            if(left<split.Length)
            {
                clips[index]=split with { Length=left };
                clips.Insert(index+1,split with { Id=Guid.NewGuid(), Start=split.Start+left,Length=split.Length-left });
            }
            index++;
        }
        clips.Insert(index,Promote(layer,source));
        if(clips.Count>10000)return false;
        bool added=_lengths.TryAdd(source,sourceLength),applied=false;
        try
        {
            return applied=Ripple(clips,index,Current.Layers.Where(l=>l.Id!=layerId),null,
                (0,time),(-1,layer.Length),(time,Current.Duration));
        }
        finally{if(added && !applied)_lengths.Remove(source);}
    }

    // A swap keeps the duration, other layers and captions unchanged. Split
    // at both boundaries, preserving every occurrence under the old inset.
    public bool SwapVideo(Guid layerId,Guid source,long length,Func<Guid,Guid> trackId)
    {
        if(!AcceptVideo(layerId,source,length,out var layer) || layer.Start+layer.Length>Current.Duration)
            return false;
        var clips=new List<EditClip>();
        var swaps=new List<LayerClip>();
        int selected=-1;
        long begin=layer.Start,end=begin+layer.Length;
        for(int i=0;i<Current.Clips.Count;i++)
        {
            var cut=Current.Clips[i];
            long start=Current.At(i),stop=start+cut.Length;
            if(stop<=begin || start>=end){clips.Add(cut);continue;}
            if(!CanLower(cut))return false;
            long a=Math.Max(start,begin),b=Math.Min(end,stop);
            if(start<a)clips.Add(cut with {Length=a-start});
            if(selected<0){selected=clips.Count;clips.Add(Promote(layer,source));}
            Guid media=trackId(cut.SourceId);
            if(media==Guid.Empty || Current.Layers.Any(l=>l.MediaId==media && l.Kind!=LayerType.Video))return false;
            var part=cut with {Id=a==start ? cut.Id : Guid.NewGuid(),Start=cut.Start+a-start,Length=b-a};
            swaps.Add(Inset(part,media,a,false,Box(layer)));
            if(b<stop)clips.Add(cut with { Id=Guid.NewGuid(),Start=cut.Start+b-start,Length=stop-b });
        }
        if(selected<0 || clips.Count>10000 || Current.Layers.Count+swaps.Count-1>2048)return false;
        var layers=Current.Layers.ToList();
        int slot=layers.IndexOf(layer);
        layers.RemoveAt(slot);
        layers.InsertRange(slot,swaps);
        if(layers.Select(l=>l.MediaId).Distinct().Count()>120 || layers.Select(l=>l.Id).Distinct().Count()!=layers.Count)return false;
        bool added=_lengths.TryAdd(source,length),applied=false;
        try{return applied=Apply(clips,selected,layers:layers);}
        finally{if(added && !applied)_lengths.Remove(source);}
    }
}

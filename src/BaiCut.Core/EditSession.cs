using System.Collections.ObjectModel;

namespace BaiCut.Core;

public enum LayerType { Video, Photo, Audio, Narration, Mic, SystemSound, Motion }
// Content coordinates remain independent of the overlay's frame on the output canvas.
public readonly record struct VideoFraming(int Zoom,int X,int Y)
{
    public static VideoFraming Default => new(100,50,50);
    [System.Text.Json.Serialization.JsonIgnore]
    public (double Left,double Top,double Right,double Bottom) Bounds
    {
        get
        {
            double margin=1-100d/Zoom, left=margin*X/100, top=margin*Y/100;
            return (left,top,margin-left,margin-top);
        }
    }
}

public sealed record LayerClip(Guid Id, LayerType Kind, long Start, long Length,
    long Offset = 0, double Volume = 1, int Scale = 28, int Left = 94, int Top = 92, int Opacity = 100)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ClipRotation? Rotation {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public MainTrackStyle? MainStyle { get; init; }
    public MotionCard? Card { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public LayerMotion? Animation {get;init;}
    public Guid? SharedSource { get; init; }
    // Existing projects omit this flag. Their sound continues to move with the picture.
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool KeepTime { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public bool CanKeepTime => Kind is LayerType.Audio or LayerType.Narration;
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public VideoFraming? Framing { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PortraitStyle? Portrait {get;init;}
    public Guid MediaId => SharedSource ?? Id;
    public bool AudioOnly => Kind is LayerType.Audio or LayerType.Narration or LayerType.Mic or LayerType.SystemSound;
    internal void Validate()
    {
        if (KeepTime && !CanKeepTime) throw new InvalidDataException("仅配乐和旁白支持固定时间。");
        if ((Kind == LayerType.Motion) != (Card != null) || Card != null && Volume != 0) throw new InvalidDataException("动效图层类型无效。");
        if(Rotation!=null&&Kind!=LayerType.Video)throw new InvalidDataException("旋转需要视频图层。");
        if (MainStyle!=null && Kind!=LayerType.Video) throw new InvalidDataException("片段样式只能随视频保存。");
        if(Portrait!=null && Kind!=LayerType.Video)throw new InvalidDataException("人像框仅适用于视频图层。");
        Portrait?.Validate();
        MainStyle?.Validate();
        Card?.Validate();
        if(Animation!=null && Kind is not (LayerType.Motion or LayerType.Photo))throw new InvalidDataException("该图层不支持贴图动效。");
        Animation?.Validate();
        if (Framing is { } view && (Kind!=LayerType.Video || view.Zoom is <100 or >400 || view.X is <0 or >100 || view.Y is <0 or >100))
            throw new InvalidDataException("画中画取景参数超出范围。");
        if (Id == Guid.Empty || MediaId == Guid.Empty || !Enum.IsDefined(Kind) || Start < 0 || Length <= 0 || Offset < 0 ||
            Start > long.MaxValue - Length || Offset > long.MaxValue - Length ||
            !double.IsFinite(Volume) || Volume is < 0 or > 1 || Scale is < 5 or > 100 ||
            Left is < 0 or > 100 || Top is < 0 or > 100 || Opacity is < 0 or > 100)
            throw new InvalidDataException("图层数据无效。");
    }

    public LayerClip? Intersect(long start, long end)
    {
        long a = Math.Max(start, Start), b = Math.Min(end, Start + Length);
        return b <= a ? null : this with { Start = a - start, Length = b - a, Offset = Offset + (a - Start) };
    }
}

// DogSC RecordingLens.swift uses nil for inheritance and an explicit none to
// suppress a scene texture in selected shots. Keep the distinction in JSON.
public enum LensMaterial { None, Crt, Vhs, Fisheye, Film, Macro, Prism }
public readonly record struct LensFinish(LensMaterial Style, int Strength = 55, int Scanlines = 50)
{
    public void Validate()
    {
        if (!Enum.IsDefined(Style) || Strength is < 0 or > 100 || Scanlines is < 0 or > 100)
            throw new InvalidDataException("镜头质感参数无效。");
    }
}

public enum TitleFace { Label, Bold, Spaced, Chapter, Serif }
public sealed record ClipText(string Value, int Placement = 2, int Color = 0, int Size = 0, TitleFace Face=TitleFace.Label);
public sealed record EditClip(Guid Id, Guid SourceId, long Start, long Length, double Volume = 1, ClipText? Caption = null)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ClipLayout? Layout {get;init;}
    // Cuts within a shot retain its identity. Existing projects need no migration.
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Guid? StoryId {get;init;}
    // Retained when an inset is moved to the main timeline. Not an active crop on the main track.
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ClipRotation? Rotation {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public InsetPlacement? Inset { get; init; }
    public PointerLook? Pointer { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public SpatialShot[]? Spatial { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ScreenRegion[]? Regions { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public bool NeedsSchema12 => Pointer?.Moves!=null;
    [System.Text.Json.Serialization.JsonIgnore]
    public bool NeedsSchema11 => Regions!=null || Caption is { Face:not TitleFace.Label } ||
        Spatial?.Any(s=>s.Curve!=null || s.SlowPush || s.LeadOffset!=0 || s.ReturnOffset!=0)==true;
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasMask => Regions?.Any(r=>r.Kind!=RegionKind.Spotlight && r.Start<Start+Length && r.End>Start)==true;
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public LensRange[]? Textures {get;init;}
    public bool SameTextures(EditClip other)=>ReferenceEquals(Textures,other.Textures)||
        Textures!=null&&other.Textures!=null&&Textures.AsSpan().SequenceEqual(other.Textures);
    public bool SameRegions(EditClip other) => SameTextures(other)&&(ReferenceEquals(Regions,other.Regions) ||
        Regions!=null && other.Regions!=null && Regions.AsSpan().SequenceEqual(other.Regions));
    public bool SameSpatial(EditClip other) => ReferenceEquals(Spatial, other.Spatial) ||
        Spatial != null && other.Spatial != null && Spatial.AsSpan().SequenceEqual(other.Spatial);
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public LensFinish? Finish { get; init; }
}
public enum FrameStyle { None = 0, WindowLight = 1, WindowDark = 2, BrowserLight = 3, BrowserDark = 4, Phone = 5, Tablet = 6 }

public readonly record struct CanvasLook(int Aspect, int Padding, int Background, int Radius = 0, int Shadow = 0, bool Chrome = false, int FrameKind = 0, int Vignette = 0, string? FrameText = null, int Exposure = 0, int Contrast = 0, int Saturation = 0, int Depth = 0, int FocusAngle = 0, double CropLeft = 0, double CropTop = 0, double CropRight = 0, double CropBottom = 0)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int RatioWidth {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int RatioHeight {get;init;}
    public FrameStyle EffectiveFrame => FrameKind != 0 ? (FrameStyle)FrameKind : (Chrome ? FrameStyle.WindowLight : FrameStyle.None);
    public bool Decorated => Radius != 0 || Shadow != 0 || Chrome || FrameKind != 0 || Vignette != 0;
    public bool ColorGraded => Exposure != 0 || Contrast != 0 || Saturation != 0;
    public bool HasCrop => CropLeft > 0 || CropTop > 0 || CropRight > 0 || CropBottom > 0;
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public LensFinish? Finish { get; init; }
    public bool GpuFx => ColorGraded || Depth > 0 || HasCrop || Finish is { Style: not LensMaterial.None, Strength: > 0 };
    public CanvasLook ForClip(EditClip clip)
    {
        var value=clip.Layout?.Apply(this)??this;
        return clip.Finish==null?value:value with {Finish=clip.Finish};
    }
    public FrameRect Frame(CaptureSize output,int width,int height,ClipRotation? rotation)=>
        rotation?.SwapsAxes==true?Frame(output,height,width):Frame(output,width,height);
    public CaptureSize Output(int width, int height, int limit)
    {
        if (limit is not (720 or 1080 or 1440 or 2160)) throw new ArgumentOutOfRangeException(nameof(limit));
        int longer = limit * 16 / 9;
        return Aspect switch
        {
            0 => CaptureSize.FromSource(width, height, limit),
            1 => new(longer, limit),
            2 => new(limit, longer),
            3 => new(limit, limit),
            4 => new(limit * 4 / 3, limit),
            5 => new(limit,limit*4/3),
            6 => new(longer,((int)Math.Round(longer/2.39/2))*2),
            7 => new(((int)Math.Round(longer/2.39/2))*2,longer),
            8 => CustomOutput(longer,limit),
            _ => throw new ArgumentOutOfRangeException(nameof(Aspect))
        };
    }

    private CaptureSize CustomOutput(int longest,int shortEdge)
    {
        double w=RatioWidth>0?RatioWidth:16,h=RatioHeight>0?RatioHeight:9;
        double k=Math.Min(shortEdge/Math.Min(w,h),longest/Math.Max(w,h));
        return new(Math.Max(2,(int)Math.Round(w*k/2)*2),Math.Max(2,(int)Math.Round(h*k/2)*2));
    }

    public FrameRect Frame(CaptureSize output, int width, int height)
    {
        int x = (output.Width * Padding / 100) & ~1;
        int y = (output.Height * Padding / 100) & ~1;
        var area = new CaptureSize(output.Width - x * 2, output.Height - y * 2).Fit(width, height);
        return area with { X = area.X + x, Y = area.Y + y };
    }
}

public sealed class EditSnapshot
{
    public ReadOnlyCollection<EditClip> Clips { get; }
    public ReadOnlyCollection<LayerClip> Layers { get; }
    public CaptionTrack Dialogue { get; }
    public TimelineMap Map { get; }
    public MarkerTrack Markers { get; private set; } = MarkerTrack.Empty;
    internal EditSnapshot WithMarkers(MarkerTrack markers)
    {
        if(ReferenceEquals(markers,Markers))return this;
        var copy=(EditSnapshot)MemberwiseClone();
        copy.Markers=markers;
        return copy;
    }
    public CanvasLook Look { get; }
    public InteractionSoundLook Sounds { get; }
    public KeyboardHintLook Keys { get; }
    public long Duration => Map.Duration;
    private readonly long[] _starts;

    internal EditSnapshot(IReadOnlyDictionary<Guid, long> lengths, IEnumerable<EditClip> clips, CanvasLook look, IEnumerable<LayerClip>? layers = null, CaptionTrack? dialogue = null, InteractionSoundLook sounds = default, KeyboardHintLook keys = default)
    {
        var array = clips.ToArray();
        foreach (var item in array) item.Pointer?.Validate();
        var tracks = layers?.ToArray() ?? [];
        foreach (var layer in tracks) layer.Validate();
        if (tracks.Select(x => x.Id).Distinct().Count() != tracks.Length || tracks.Length > 2048) throw new InvalidDataException("图层数量或编号无效。");
        Layers = Array.AsReadOnly(tracks);
        if (look.Aspect is < 0 or > 8 || look.RatioWidth is <0 or >16384 || look.RatioHeight is <0 or >16384 ||
            look.Aspect==8&&look.RatioWidth>0&&look.RatioHeight>0&&(look.RatioWidth/(double)look.RatioHeight is <.1 or >10) || look.Background is < 0 or > 7 || look.Padding is < 0 or > 30 ||
            look.Radius is < 0 or > 12 || look.Shadow is < 0 or > 100 || look.FrameKind is < 0 or > 6 || look.Vignette is < 0 or > 100 ||
            look.FrameText is { Length: > 120 } || look.FrameText?.Contains('\0') == true ||
            look.Exposure is < -50 or > 50 || look.Contrast is < -50 or > 50 || look.Saturation is < -100 or > 100 ||
            look.Depth is < 0 or > 100 || look.FocusAngle is < -90 or > 90 ||
            !double.IsFinite(look.CropLeft) || !double.IsFinite(look.CropTop) || !double.IsFinite(look.CropRight) || !double.IsFinite(look.CropBottom) ||
            look.CropLeft is < 0 or > 0.85 || look.CropTop is < 0 or > 0.85 || look.CropRight is < 0 or > 0.85 || look.CropBottom is < 0 or > 0.85 ||
            look.CropLeft + look.CropRight > 0.90 || look.CropTop + look.CropBottom > 0.90)
            throw new ArgumentOutOfRangeException(nameof(look));
        look.Finish?.Validate();
        foreach (var clip in array)
        {
            LensRange.Validate(clip.Textures);clip.Layout?.Validate();clip.Inset?.Validate(); clip.Finish?.Validate(); SpatialShot.Validate(clip.Spatial);
            if(clip.Regions is not { } effects) continue;
            if(effects.Length>1024)throw new InvalidDataException("单段局部效果数量过多。");
            foreach(var region in effects)
            {
                if(region==null)throw new InvalidDataException("缺失局部效果数据。");
                region.Validate();
            }
        }
        sounds.Validate();
        Sounds = sounds;
        if (keys.Scale != 0 || keys.Opacity != 0 || keys.BackgroundOpacity != 0 || keys.Enabled || keys.Edits != null) keys.Validate();
        Keys = keys;
        if (array.Any(c => !double.IsFinite(c.Volume) || c.Volume is < 0 or > 1))
            throw new ArgumentOutOfRangeException(nameof(clips));
        if (array.Any(c => c.Caption is { } t && (t.Value is not { Length: > 0 and <= 120 } ||
            t.Placement is < 0 or > 2 || t.Color is < 0 or > 3 || t.Size is < 0 or > 2 || !Enum.IsDefined(t.Face))))
            throw new ArgumentException("Invalid caption.", nameof(clips));
        Look = look;
        Map = new TimelineMap(lengths, array.Select(c => new Cut(c.Id, c.SourceId, c.Start, c.Length)));
        if (keys.Edits is { Count: > 0 } hints && hints[^1].End > Map.Duration)
            throw new InvalidDataException("按键提示超出了时间线。");
        Dialogue = dialogue ?? CaptionTrack.Empty;
        if (Dialogue.Cues.Count > 0 && Dialogue.Cues[^1].End > Map.Duration) throw new InvalidDataException("字幕超出了时间线。");
        Clips = Array.AsReadOnly(array);
        _starts = new long[array.Length];
        for (int i = 1; i < array.Length; i++) _starts[i] = _starts[i - 1] + array[i - 1].Length;
    }

    public int Find(long cursor)
    {
        int i = Array.BinarySearch(_starts, Math.Clamp(cursor, 0, Duration - 1));
        return i >= 0 ? i : ~i - 1;
    }

    public long At(int index) => _starts[index];

    // Different cut boundaries can represent identical video/audio samples. Walk both
    // timelines together so a split, caption change, or its undo keeps the player alive.
    public bool SamePlaybackAs(EditSnapshot other) => Keys == other.Keys && SameDecoderInputAs(other);
    // XAML composites keyboard badges above the decoder surface. Keep the player
    // alive on style and range edits without treating the exported image as equal.
    public bool SameDecoderInputAs(EditSnapshot other) => SameMediaAs(other, true);
    public bool SameAudioAs(EditSnapshot other) => SameMediaAs(other, false);
    private bool SameMediaAs(EditSnapshot other, bool video)
    {
        if (Duration != other.Duration || Sounds != other.Sounds) return false;
        if(Sounds.Typing!=TypingVoice.Off&&!ReferenceEquals(Keys.Edits,other.Keys.Edits))return false;
        static IEnumerable<(long,long,long,TitleSound,int)> TitleSounds(IReadOnlyList<LayerClip> layers)
            =>layers.Where(l=>l.Card?.Art is {Sound:not TitleSound.None,Volume:>0})
                .Select(l=>(l.Start,l.Offset,l.Length,l.Card!.Art!.Sound,l.Card.Art.Volume));
        if(!TitleSounds(Layers).SequenceEqual(TitleSounds(other.Layers)))return false;
        if (video)
        {
            if (!LayerLanes.PlaybackRuns(Layers).SequenceEqual(LayerLanes.PlaybackRuns(other.Layers))) return false;
        }
        else
        {
            static IEnumerable<(Guid,LayerType,long,long,long,double)> SoundParts(IReadOnlyList<LayerClip> layers) =>
                layers.Where(x=>x.Kind!=LayerType.Photo && x.Card==null && x.Volume>0)
                    .Select(x=>(x.MediaId,x.Kind,x.Start,x.Offset,x.Length,x.Volume));
            if (!SoundParts(Layers).SequenceEqual(SoundParts(other.Layers))) return false;
        }
        long position = 0;
        int i = 0, j = 0;
        while (position < Duration)
        {
            var a = Clips[i];
            var b = other.Clips[j];
            if (a.SourceId != b.SourceId || a.Volume != b.Volume || video && (!a.SameRegions(b) || !a.SameSpatial(b) || a.Finish != b.Finish || a.Rotation != b.Rotation || a.Layout!=b.Layout || !PointerLook.Same(a.Pointer, b.Pointer)) ||
                a.Start - At(i) != b.Start - other.At(j)) return false;
            long endA = At(i) + a.Length, endB = other.At(j) + b.Length;
            position = Math.Min(endA, endB);
            if (endA == position) i++;
            if (endB == position) j++;
        }
        return true;
    }
}

public sealed partial class EditSession
{
    public const long Minimum = FrameSchedule.TicksPerSecond / 30;
    private readonly Dictionary<Guid, long> _lengths = new();
    private readonly List<(EditSnapshot State, int Index)> _undo = [];
    private readonly List<(EditSnapshot State, int Index)> _redo = [];
    public EditSnapshot Current { get; private set; }
    public int Selected { get; private set; }
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public EditClip Selection => Current.Clips[Selected];

    public EditSession(Guid source, long duration, PointerLook? pointer = null, IEnumerable<EditorMark>? marks = null) : this(new Dictionary<Guid, long> { [source] = duration },
        [new EditClip(Guid.NewGuid(), source, 0, duration) { Pointer = pointer }], default,marks:marks)
    { }

    public EditSession(IReadOnlyDictionary<Guid, long> lengths, IEnumerable<EditClip> clips, CanvasLook look, IEnumerable<LayerClip>? layers = null, CaptionTrack? dialogue = null, InteractionSoundLook sounds = default, KeyboardHintLook keys = default, IEnumerable<EditorMark>? marks = null)
    {
        _lengths = new(lengths);
        Current = new EditSnapshot(_lengths, clips, look, layers, dialogue, sounds, keys).WithMarkers(MarkerTrack.From(marks));
    }

    public void Select(int index) => Selected = Math.Clamp(index, 0, Current.Clips.Count - 1);

    private bool Apply(IEnumerable<EditClip> clips, int selected, CanvasLook? look = null, IEnumerable<LayerClip>? layers = null, CaptionTrack? dialogue = null, InteractionSoundLook? sounds = null, KeyboardHintLook? keys = null, MarkerTrack? markers = null)
    {
        var next = new EditSnapshot(_lengths, clips, look ?? Current.Look, layers ?? Current.Layers, dialogue ?? Current.Dialogue, sounds ?? Current.Sounds, keys ?? Current.Keys);
        return CommitState(next.WithMarkers(markers??Current.Markers),selected);
    }

    private bool CommitState(EditSnapshot next,int selected)
    {
        _undo.Add((Current, Selected));
        if (_undo.Count > 100) _undo.RemoveAt(0);
        _redo.Clear();
        Current = next;
        Select(selected);
        return true;
    }

    public bool SetPointerLook(PointerLook? look) => !PointerLook.Same(Selection.Pointer, look) && Replace(Selection with { Pointer = look });

    public void Append(Guid source, long duration, PointerLook? pointer = null,IEnumerable<EditorMark>? marks=null) => AppendRange(source, duration, 0, duration, pointer,marks);

    public void AppendRange(Guid source, long duration, long start, long length, PointerLook? pointer = null,IEnumerable<EditorMark>? marks=null)
    {
        if (duration < 1 || source == Guid.Empty || (_lengths.TryGetValue(source, out long old) && old != duration))
            throw new ArgumentOutOfRangeException(nameof(duration));
        if (start < 0 || length < 1 || length > duration || start > duration - length)
            throw new ArgumentOutOfRangeException(nameof(length));
        var combined=Current.Markers.Merge(marks);
        _lengths[source] = duration;
        Apply(Current.Clips.Append(new EditClip(Guid.NewGuid(), source, start, length) { Pointer = pointer }), Current.Clips.Count,markers:combined);
    }

    // The importer supplies fresh media IDs so even a copy of the current project
    // can be appended. Use one checked commit and retain the receiving canvas.
    public bool AppendProject(EditSession other, Func<Guid, IReadOnlyList<KeyboardEvent>?>? lookup = null)
    {
        var target=Current;
        var incoming=other.Current;
        if(target.Clips.Count+incoming.Clips.Count>10000 || target.Layers.Count+incoming.Layers.Count>2048 ||
            target.Dialogue.Cues.Count+incoming.Dialogue.Cues.Count>10000)
            throw new InvalidDataException("合并后超出工程规模。");
        var lengths=new Dictionary<Guid,long>(_lengths);
        foreach(var item in other._lengths)
            if(!lengths.TryAdd(item.Key,item.Value)) throw new InvalidDataException("新项目素材编号冲突。");
        long offset=target.Duration;
        var layers=target.Layers.Concat(incoming.Layers.Select(l=>l with { Start=checked(offset+l.Start) }));
        var cues=target.Dialogue.Cues.Concat(incoming.Dialogue.Cues.Select(c=>c with
        {
            Start=checked(offset+c.Start),End=checked(offset+c.End)
        }));
        var keys = target.Keys;
        if (keys.Edits != null || incoming.Keys.Edits != null)
        {
            lookup ??= _ => null;
            var merged = KeyboardHintTrack.Resolve(target, lookup).ToList();
            merged.AddRange(KeyboardHintTrack.Resolve(incoming, lookup).Select(w =>
                w with{Start=checked(offset+w.Start),End=checked(offset+w.End)}));
            if (keys.Scale == 0) keys = new KeyboardHintLook(Enabled: incoming.Keys.Enabled);
            keys = keys with { Edits = merged.AsReadOnly() };
        }
        var result=new EditSession(lengths,target.Clips.Concat(incoming.Clips),target.Look,layers,
            new CaptionTrack(cues,target.Dialogue.Style,target.Dialogue.Visible),target.Sounds,keys);
        result.Current=result.Current.WithMarkers(target.Markers.Merge(incoming.Markers.Items));
        result.Select(target.Clips.Count);
        return CommitDraft(target,result);
    }

    public bool InsertSource(long at, Guid source, long duration) =>
        InsertRange(at,source,duration,0,duration,volume:0);

    // The insertion cursor is on the programme clock. The selected range is on
    // the source clock. Publish the split and all connected tracks in one edit.
    public bool InsertRange(long at,Guid source,long duration,long start,long length,
        PointerLook? pointer=null,double volume=1,IEnumerable<LayerClip>? tracks=null,IEnumerable<EditorMark>? marks=null)
    {
        if(at<0||at>Current.Duration||!ValidRange(source,duration,start,length)||
           length>long.MaxValue-Current.Duration||!double.IsFinite(volume)||volume is <0 or >1)return false;
        int index=at==Current.Duration?Current.Clips.Count:Current.Find(at);
        bool split=index<Current.Clips.Count&&at>Current.At(index);
        if(Current.Clips.Count+(split?2:1)>10000)return false;
        var linked=tracks?.ToArray()??[];
        if(linked.Any(t=>t.Start!=at||t.Length>length))return false;
        var markers=Current.Markers.Merge(marks);
        var clips=Current.Clips.ToList();
        if(split)
        {
            var original=clips[index];
            long left=at-Current.At(index);
            clips[index]=original with {Length=left};
            clips.Insert(++index,original with {Id=Guid.NewGuid(),Start=original.Start+left,Length=original.Length-left});
        }
        clips.Insert(index,new EditClip(Guid.NewGuid(),source,start,length,volume){Pointer=pointer});
        bool added=_lengths.TryAdd(source,duration),committed=false;
        try
        {
            if(!RippleTracks(clips,index,Current.Layers,linked,Current.Dialogue,(0,at),(-1,length),(at,Current.Duration)))return false;
            Current=Current.WithMarkers(markers);
            return committed=true;
        }
        finally { if(added&&!committed)_lengths.Remove(source); }
    }

    public bool Split(long pts)
    {
        int index = Current.Find(pts);
        var clips = Current.Clips.ToList();
        var cut = clips[index];
        long t = pts - Current.At(index);
        if (t < Minimum || cut.Length - t < Minimum) return false;
        clips[index] = cut with { Length = t };
        clips.Insert(index + 1, cut with { Id = Guid.NewGuid(), StoryId=cut.StoryId??cut.Id, Start = cut.Start + t, Length = cut.Length - t });
        return Apply(clips, index + 1);
    }

    // Ripple only the occurrence under the playhead. A selected timed object
    // owns its edit, even if the pointer has since left its extent.
    public bool QuickTrim(long point,bool left,out long cursor,Guid? layer=null,Guid? cue=null)
    {
        cursor=point;
        if(point<=0 || point>=Current.Duration || layer!=null && cue!=null)return false;
        bool Within(long start,long end)=>point>start && point<end &&
            (left?end-point:point-start)>=Minimum;
        if(layer.HasValue)
        {
            var item=Current.Layers.FirstOrDefault(x=>x.Id==layer);
            if(item==null || !Within(item.Start,item.Start+item.Length))return false;
            var slice=item.Intersect(left?point:item.Start,left?item.Start+item.Length:point);
            return slice!=null && SetLayer(slice with {Start=left?point:item.Start});
        }
        if(cue.HasValue)
        {
            var row=Current.Dialogue.At(point);
            if(row==null || row.Id!=cue || !Within(row.Start,row.End))return false;
            return SetDialogue(Current.Dialogue.With(left?row with {Start=point}:row with {End=point}));
        }
        int index=Current.Find(point);
        long begin=Current.At(index),end=begin+Current.Clips[index].Length;
        if(!Within(begin,end) || !TrimClip(index,left?point-begin:0,left?0:end-point))return false;
        cursor=left?begin:point;
        return true;
    }

    public bool Trim(long left,long right)=>TrimClip(Selected,left,right);
    private bool TrimClip(int index,long left,long right)
    {
        var cut=Current.Clips[index];
        if (left < 0 || right < 0 || left > cut.Length - Minimum || right > cut.Length - Minimum - left || left + right == 0)
            return false;
        long at=Current.At(index),end=at+cut.Length;
        var clips=Current.Clips.ToArray();
        clips[index]=cut with {Start=cut.Start+left,Length=cut.Length-left-right};
        return Rearrange(clips,index,(0,at),(at+left,end-right),(end,Current.Duration));
    }

    public bool Delete()
    {
        if (Current.Clips.Count <= 1) return false;
        var clips = Current.Clips.ToList();
        long at = Current.At(Selected);
        clips.RemoveAt(Selected);
        return Rearrange(clips, Selected, (0, at), (at + Selection.Length, Current.Duration));
    }

    public bool Duplicate()
    {
        var clips = Current.Clips.ToList();
        clips.Insert(Selected + 1, Selection with { Id = Guid.NewGuid(), StoryId=null });
        long start = Current.At(Selected), end = start + Selection.Length;
        return Rearrange(clips, Selected + 1, (0, end), (start, end), (end, Current.Duration));
    }

    public bool CopyAfter(EditClip source)
    {
        if (!_lengths.TryGetValue(source.SourceId, out var length) || source.Start < 0 ||
            source.Length < 1 || source.Start > length - source.Length) return false;
        var clips = Current.Clips.ToList();
        clips.Insert(Selected + 1, source with { Id = Guid.NewGuid(), StoryId=null });
        long end = Current.At(Selected) + Selection.Length;
        return Rearrange(clips, Selected + 1, (0, end), (-1, source.Length), (end, Current.Duration));
    }

    public bool PasteStyle(EditClip source) => Replace(Selection with
    {
        Volume = source.Volume,
        Caption = source.Caption is { } style && Selection.Caption is { } caption ? style with { Value = caption.Value } : Selection.Caption
    });

    public bool CanMergeWithNext(int index)
    {
        if (index < 0 || index + 1 >= Current.Clips.Count) return false;
        var a = Current.Clips[index];
        var b = Current.Clips[index + 1];
        return a.SourceId == b.SourceId && a.Start + a.Length == b.Start &&
            a.Volume==b.Volume && a.Rotation==b.Rotation && a.Layout==b.Layout && a.Caption==b.Caption && a.Inset==b.Inset && a.Finish==b.Finish && a.SameSpatial(b) && a.SameRegions(b) &&
            PointerLook.Same(a.Pointer,b.Pointer);
    }

    public bool MergeWithNext(int index)
    {
        if (!CanMergeWithNext(index)) return false;
        var clips = Current.Clips.ToList();
        var a = clips[index];
        var b = clips[index + 1];
        clips[index] = a with { Length = a.Length + b.Length };
        clips.RemoveAt(index + 1);
        return Apply(clips, index);
    }

    public bool PasteAttributesRange(EditClip source, int from, int to, bool volume, bool pointer, bool caption,
        Func<Guid, bool>? canApplyPointer = null,ClipLayout? layout=null,LayerClip? camera=null,bool rotation=false)
    {
        if (!volume && !pointer && !caption && layout==null && camera==null && !rotation)return false;
        int lo = Math.Clamp(Math.Min(from, to), 0, Current.Clips.Count - 1);
        int hi = Math.Clamp(Math.Max(from, to), 0, Current.Clips.Count - 1);
        var clips = Current.Clips.ToArray();
        bool changed = false;
        for (int i = lo; i <= hi; i++)
        {
            var cur = clips[i];
            var next = cur;
            if(layout!=null)next=next with{Layout=layout};
            if(rotation)next=next with{Rotation=source.Rotation};
            if (volume) next = next with { Volume = source.Volume };
            if (pointer && (source.Pointer == null || source.Pointer.Mode == LensMode.Fixed || canApplyPointer == null || canApplyPointer(cur.SourceId)))
                next = next with { Pointer = source.Pointer };
            if (caption && source.Caption is { } style && cur.Caption is { } existing)
                next = next with { Caption = style with { Value = existing.Value } };
            if (next != cur) { clips[i] = next; changed = true; }
        }
        var layers=Current.Layers.ToList();
        if(camera is {Kind:LayerType.Video})
        {
            long begin=Current.At(lo),end=Current.At(hi)+clips[hi].Length;
            var items=new List<LayerClip>();
            foreach(var layer in layers)
            {
                long last=layer.Start+layer.Length;
                if(layer.Kind!=LayerType.Video||last<=begin||layer.Start>=end){items.Add(layer);continue;}
                var copy=layer with{Scale=camera.Scale,Opacity=camera.Opacity,Left=camera.Left,Top=camera.Top,
                    Portrait=camera.Portrait,Framing=camera.Framing,Rotation=camera.Rotation};
                if(copy==layer){items.Add(layer);continue;}
                changed=true;
                long start=Math.Max(layer.Start,begin),stop=Math.Min(last,end);
                if(layer.Start<start)items.Add(layer with{Id=Guid.NewGuid(),SharedSource=layer.MediaId,Length=start-layer.Start});
                items.Add(copy with{Start=start,Offset=layer.Offset+start-layer.Start,Length=stop-start});
                if(stop<last)items.Add(layer with{Id=Guid.NewGuid(),SharedSource=layer.MediaId,Start=stop,Length=last-stop,Offset=layer.Offset+stop-layer.Start});
            }
            if(items.Count>2048)return false;
            layers=items;
        }
        return changed && Apply(clips, Selected,layers:layers);
    }

    public bool ResetLayout()=>Selection.Layout!=null && Replace(Selection with{Layout=null});

    public bool SlideBoundary(int right, long cursor)
    {
        if (right < 1 || right >= Current.Clips.Count || cursor == Current.At(right)) return false;
        var list = Current.Clips.ToArray();
        var a = list[right - 1];
        var b = list[right];
        if (a.SourceId != b.SourceId || a.Start + a.Length != b.Start || a.Volume != b.Volume ||
            cursor - Current.At(right - 1) < Minimum || cursor > Current.At(right) + b.Length - Minimum) return false;
        long delta = cursor - Current.At(right);
        list[right - 1] = a with { Length = a.Length + delta };
        list[right] = b with { Start = b.Start + delta, Length = b.Length - delta };
        return Apply(list, Selected);
    }

    public bool Move(int delta)
    {
        int to = Selected + delta;
        if (to < 0 || to >= Current.Clips.Count || delta == 0) return false;
        var clips = Current.Clips.ToList();
        clips.RemoveAt(Selected);
        clips.Insert(to, Selection);
        long at = Current.At(Selected), end = at + Selection.Length;
        long dest = Current.At(to);
        if (delta < 0)
            return Rearrange(clips, to, (0, dest), (at, end), (dest, at), (end, Current.Duration));
        long last = dest + Current.Clips[to].Length;
        return Rearrange(clips, to, (0, at), (end, last), (at, end), (last, Current.Duration));
    }

    // A cut, trim or move is a list of source spans in the old timeline.
    // Reuse each media handle when a layer is split. Negative starts insert an empty gap.
    private bool Rearrange(IReadOnlyList<EditClip> clips, int selected, params (long Begin, long End)[] spans)
        => Ripple(clips, selected, Current.Layers, null, spans);

    private bool Ripple(IReadOnlyList<EditClip> clips, int selected, IEnumerable<LayerClip> sourceLayers, LayerClip? added,
        params (long Begin,long End)[] spans)
    {
        return RippleFrom(clips,selected,sourceLayers,added,Current.Dialogue,spans);
    }

    private bool RippleFrom(IReadOnlyList<EditClip> clips,int selected,IEnumerable<LayerClip> sourceLayers,
        LayerClip? added,CaptionTrack dialogue,params (long Begin,long End)[] spans)
        => RippleTracks(clips,selected,sourceLayers,added==null?[]:[added],dialogue,spans);

    private bool RippleTracks(IReadOnlyList<EditClip> clips,int selected,IEnumerable<LayerClip> sourceLayers,
        IEnumerable<LayerClip> additions,CaptionTrack dialogue,params (long Begin,long End)[] spans)
    {
        // A held bed belongs to programme time. A reorder must not splice it, and
        // a shorter programme clips its tail without jumping to a new source offset.
        long outputEnd=0;
        foreach(var span in spans)outputEnd=checked(outputEnd+span.End-Math.Max(0,span.Begin));
        var track = dialogue.Slice(spans);
        var keys = Current.Keys.Slice(spans);
        var result = new List<LayerClip>();
        foreach (var layer in sourceLayers)
        {
            if (layer.KeepTime)
            {
                if(layer.Start<outputEnd)result.Add(layer.Start+layer.Length<=outputEnd
                    ?layer:layer with {Length=outputEnd-layer.Start});
                continue;
            }
            long position = 0;
            int initial = result.Count;
            foreach (var (begin, end) in spans)
            {
                if (begin < 0) { position += end; continue; }
                if (layer.Intersect(begin, end) is { } slice)
                {
                    slice = slice with { Start = position + slice.Start };
                    if (result.Count == initial) result.Add(slice);
                    else
                    {
                        var prior = result[^1];
                        if (prior.Start + prior.Length == slice.Start &&
                            (prior.Kind == LayerType.Photo || prior.Offset + prior.Length == slice.Offset))
                            result[^1] = prior with { Length = prior.Length + slice.Length };
                        else result.Add(slice with { Id = Guid.NewGuid(), SharedSource = layer.MediaId });
                    }
                }
                if(result.Count>2048)return false;
                position += end - begin;
            }
        }
        result.AddRange(additions);
        return result.Count <= 2048 && result.Select(x=>x.MediaId).Distinct().Count()<=120 &&
            Apply(clips, selected, layers: result, dialogue: track, keys: keys);
    }

    private bool Replace(EditClip cut)
    {
        if (cut == Selection) return false;
        var clips = Current.Clips.ToArray();
        clips[Selected] = cut;
        return Apply(clips, Selected);
    }

    public bool SetStems(Guid mic, Guid system)
    {
        long at = Current.At(Selected);
        if (Current.Layers.Count > 2046 || Current.Layers.Select(x => x.MediaId).Distinct().Count() > 118 ||
            Current.Layers.Any(x => x.Kind is LayerType.Mic or LayerType.SystemSound &&
                x.Start < at + Selection.Length && x.Start + x.Length > at)) return false;
        var clips = Current.Clips.ToArray();
        clips[Selected] = Selection with { Volume = 0 };
        var layers = Current.Layers.ToList();
        layers.Add(new(mic, LayerType.Mic, at, Selection.Length, Selection.Start, Selection.Volume));
        layers.Add(new(system, LayerType.SystemSound, at, Selection.Length, Selection.Start, Selection.Volume));
        return Apply(clips, Selected, layers: layers);
    }

    public bool SplitLayer(Guid id,long point,out Guid right)
    {
        right=Guid.Empty;
        var layers=Current.Layers.ToList();
        int index=layers.FindIndex(x=>x.Id==id);
        if(index<0||layers.Count>=2048)return false;
        var item=layers[index];
        long split=point-item.Start;
        if(split<Minimum||split>item.Length-Minimum)return false;
        right=Guid.NewGuid();
        layers[index]=item with{Length=split};
        layers.Insert(index+1,item with{Id=right,SharedSource=item.MediaId,Start=point,
            Offset=item.Offset+split,Length=item.Length-split});
        return Apply(Current.Clips,Selected,layers:layers);
    }

    public bool SetLayer(LayerClip layer)
    {
        var layers = Current.Layers.ToList();
        int i = layers.FindIndex(x => x.Id == layer.Id);
        if (i >= 0 && layers[i] == layer) return false;
        if (i < 0) layers.Add(layer);
        else layers[i] = layer;
        return Apply(Current.Clips, Selected, layers: layers);
    }

    public bool RemoveLayer(Guid id) => Current.Layers.Any(x => x.Id == id) &&
        Apply(Current.Clips, Selected, layers: Current.Layers.Where(x => x.Id != id));

    public bool UseDerived(Guid id, long duration, bool insert = false)
    {
        if (id == Guid.Empty || duration <= 0 || _lengths.ContainsKey(id)) return false;
        _lengths.Add(id, duration);
        var updated = Current.Clips.ToList();
        var clip = new EditClip(Guid.NewGuid(), id, 0, duration, Selection.Volume, insert ? null : Selection.Caption);
        if (insert) updated.Insert(Selected + 1, clip);
        else updated[Selected] = clip;
        long at = Current.At(Selected), end = at + Selection.Length;
        if (insert) return Rearrange(updated, Selected + 1, (0, end), (-1, duration), (end, Current.Duration));
        if (duration == Selection.Length) return Apply(updated, Selected);
        return Rearrange(updated, Selected, (0, at + Math.Min(Selection.Length, duration)),
            (-1, Math.Max(0, duration - Selection.Length)), (end, Current.Duration));
    }

    public bool StyleCaptions(int placement, int color, int size)
    {
        var list = Current.Clips.Select(c => c.Caption is { } text
            ? c with { Caption = text with { Placement = placement, Color = color, Size = size } } : c).ToArray();
        return !Current.Clips.SequenceEqual(list) && Apply(list, Selected);
    }

    public bool SetText(ClipText? text) => Replace(Selection with { Caption = text });
    public bool SetVolume(double volume) => Replace(Selection with { Volume = Math.Clamp(volume, 0, 1) });
    public bool AddSpatial(SpatialShot timeline)
    {
        if (timeline.Start < 0 || timeline.End > Current.Duration || timeline.End <= timeline.Start) return false;
        var clips = Current.Clips.ToArray();
        for (int i=Current.Find(timeline.Start); i<clips.Length && Current.At(i)<timeline.End; i++)
        {
            var clip = clips[i];
            long delta = clip.Start - Current.At(i);
            var local = timeline with { Start = timeline.Start+delta, End = timeline.End+delta };
            var shots = (clip.Spatial ?? []).Where(s=>s.End>clip.Start && s.Start<clip.Start+clip.Length).ToList();
            if (shots.Any(s=>s.Start<local.End && s.End>local.Start)) return false;
            shots.Add(local);
            clips[i] = clip with { Spatial = shots.OrderBy(s=>s.Start).ToArray() };
        }
        return Apply(clips,Current.Find(timeline.Start));
    }

    public bool SetSpatial(SpatialShot[]? shots)
    {
        SpatialShot.Validate(shots);
        var next = Selection with { Spatial = shots?.ToArray() };
        return !next.SameSpatial(Selection) && Replace(next);
    }

    public bool SetFinish(int first, int last, LensFinish? finish)
    {
        finish?.Validate();
        if (first < 0 || last < first || last >= Current.Clips.Count) return false;
        var clips = Current.Clips.ToArray();
        bool changed = false;
        for (int i = first; i <= last; i++)
            if (clips[i].Finish != finish) { clips[i] = clips[i] with { Finish = finish }; changed = true; }
        return changed && Apply(clips, Selected);
    }

    public bool SetCanvas(CanvasLook look) => look != Current.Look && Apply(Current.Clips, Selected, look);
    public bool SetSounds(InteractionSoundLook sounds) { sounds.Validate(); return sounds != Current.Sounds && Apply(Current.Clips, Selected, sounds: sounds); }
    public bool SetKeys(KeyboardHintLook keys) { keys.Validate(); return keys != Current.Keys && Apply(Current.Clips, Selected, keys: keys); }

    public EditSnapshot Range(int first, int last)
    {
        if (first < 0 || first > last || last >= Current.Clips.Count) throw new ArgumentOutOfRangeException(nameof(last));
        if (first == 0 && last == Current.Clips.Count - 1) return Current;
        long begin = Current.At(first), end = Current.At(last) + Current.Clips[last].Length;
        return Range(new TimeSpan90(begin,end));
    }

    public bool ApplySubtitles(IReadOnlyList<Subtitle> cues)
    {
        if (cues.Count == 0 || cues[0].Start >= Current.Duration) return false;
        var output = new List<EditClip>();
        int j = 0;
        for (int i = 0; i < Current.Clips.Count; i++)
        {
            var cut = Current.Clips[i];
            long at = Current.At(i), stop = at + cut.Length;
            while (at < stop)
            {
                while (j < cues.Count && cues[j].End <= at) j++;
                var within = j < cues.Count && cues[j].Start <= at;
                long until = j >= cues.Count ? stop : Math.Min(stop, within ? cues[j].End : cues[j].Start);
                if (until <= at) throw new InvalidDataException("无效字幕位置。");
                output.Add(cut with
                {
                    Id = at == Current.At(i) ? cut.Id : Guid.NewGuid(),
                    Start = cut.Start + at - Current.At(i),
                    Length = until - at,
                    Caption = within ? new ClipText(cues[j].Text) : null
                });
                at = until;
            }
        }
        if (output.Count > 10000) throw new InvalidDataException("字幕过多，请分段导入。");
        return Apply(output, 0);
    }

    public bool Undo() => Restore(_undo, _redo);
    public bool Redo() => Restore(_redo, _undo);
    private bool Restore(List<(EditSnapshot, int)> from, List<(EditSnapshot, int)> to)
    {
        if (from.Count == 0) return false;
        to.Add((Current, Selected));
        (Current, Selected) = from[^1];
        from.RemoveAt(from.Count - 1);
        return true;
    }

    public static TimeSpan Time(long ticks) =>
        TimeSpan.FromTicks(checked((long)(((Int128)ticks * TimeSpan.TicksPerSecond + 45_000) / 90_000)));
    public static long Ticks(TimeSpan time) =>
        checked((long)(((Int128)time.Ticks * 90_000 + TimeSpan.TicksPerSecond / 2) / TimeSpan.TicksPerSecond));
}

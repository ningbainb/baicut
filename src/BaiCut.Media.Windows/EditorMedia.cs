using System.Text.Json;
using BaiCut.Core;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Media.Editing;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;
using Windows.UI;

namespace BaiCut.Media.Windows;

public sealed class VideoAsset
{
    internal MediaClip Source { get; }
    private long _videoLead=-1;
    internal void ObserveLead(ReadOnlySpan<byte> movie)
    {
        if(Volatile.Read(ref _videoLead)>=0)return;
        long lead;
        try{lead=VideoGaps.ReorderingLead(movie);}
        catch(InvalidDataException){lead=0;}
        Interlocked.CompareExchange(ref _videoLead,lead,-1);
    }
    internal long VideoLead
    {
        get
        {
            long prior=Volatile.Read(ref _videoLead);
            if(prior>=0)return prior;
            if(!LocalFrames.IsMovie(Path)||!System.IO.Path.IsPathFullyQualified(Path)||Path.StartsWith(@"\\",StringComparison.Ordinal))return 0;
            try{ObserveLead(Mp4Movie.Metadata(Path));}
            catch(Exception ex)when(ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
            {Interlocked.CompareExchange(ref _videoLead,0,-1);}
            return Volatile.Read(ref _videoLead);
        }
    }
    public Guid Id { get; }
    public string Path { get; }
    public int Width { get; }
    public int Height { get; }
    public double Fps { get; }
    // Generated title plates are lightweight, but must not lower an edit's
    // output resolution when they happen to occupy the first frame.
    public CaptureSize? TitleCanvas {get;private init;}
    public long Duration { get; }
    // This immutable fact used to cross the WinRT boundary for every visible
    // cut on every timeline scroll, even for hundreds of copies of one asset.
    public bool HasAudio { get; }
    public PointerSource? Pointer { get; private init; }
    public IReadOnlyList<KeyboardEvent> Keys { get; private init; } = [];

    internal VideoAsset(Guid id, string path, MediaClip source)
    {
        Id = id;
        Path = path;
        Source = source;
        HasAudio = source.EmbeddedAudioTracks.Count > 0;
        var props = source.GetVideoEncodingProperties();
        Width = (int)props.Width;
        Height = (int)props.Height;
        Fps = props.FrameRate.Denominator > 0 ? (double)props.FrameRate.Numerator / props.FrameRate.Denominator : 30;
        Duration = EditSession.Ticks(source.OriginalDuration);
        if (Width < 2 || Height < 2 || Duration < 1) throw new InvalidDataException("未找到可用的视频画面。");
    }

    internal static VideoAsset ForPreview(VideoAsset original,string path,MediaClip clip)
        => new(original.Id,path,clip) { Pointer=original.Pointer,Keys=original.Keys,TitleCanvas=original.TitleCanvas };

    public static async Task<VideoAsset> Load(string path, Guid? id = null,CaptureSize? titleCanvas=null)
    {
        if(titleCanvas is {} c&&(c.Width is <2 or >16384||c.Height is <2 or >16384))
            throw new InvalidDataException("无效的标题画布尺寸。");
        ProductionCapture.PrepareReader(path);
        var input = await StorageFile.GetFileFromPathAsync(System.IO.Path.GetFullPath(path));
        var source = await MediaClip.CreateFromFileAsync(input);
        var track = await PointerSource.Load(input.Path);
        var keys = await LoadKeysAsync(input.Path);
        return new(id ?? Guid.NewGuid(), input.Path, source) { Pointer = track, Keys = keys,TitleCanvas=titleCanvas };
    }

    private static async Task<IReadOnlyList<KeyboardEvent>> LoadKeysAsync(string path)
    {
        string file = System.IO.Path.ChangeExtension(path, ".keys.json");
        try
        {
            if (!File.Exists(file)) return [];
            var info = new FileInfo(file);
            if (info.Length == 0 || info.Length > 5 * 1024 * 1024 || info.Attributes.HasFlag(System.IO.FileAttributes.ReparsePoint)) return [];
            var items = JsonSerializer.Deserialize<KeyboardEvent[]>(await File.ReadAllTextAsync(file).ConfigureAwait(false), JsonSerializerOptions.Web);
            return items is { Length: > 0 } ? items.Where(k => k.Tick >= 0 && Enum.IsDefined(k.Activity)).OrderBy(k => k.Tick).ToArray() : [];
        }
        catch (Exception) { return []; }
    }

    internal MediaClip Extract(EditClip edit, bool video = true, long timelineStart = 0, CanvasLook look = default, FollowTrack? prepared = null)
    {
        var result = Source.Clone();
        var begin = EditSession.Time(edit.Start);
        var end = edit.Start + edit.Length == Duration ? result.OriginalDuration : EditSession.Time(edit.Start + edit.Length);
        result.TrimTimeFromStart = begin;
        result.TrimTimeFromEnd = result.OriginalDuration - end;
        result.Volume = edit.Volume;
        if (video && Effect(edit,timelineStart,look,prepared) is { } effect)
            result.VideoEffectDefinitions.Add(effect);
        return result;
    }

    internal global::Windows.Media.Effects.VideoEffectDefinition? Effect(EditClip edit,long timelineStart,
        CanvasLook look,FollowTrack? prepared)
    {
        look = look.ForClip(edit);
        if (edit.Rotation!=null || edit.Textures!=null || edit.Regions != null || edit.Spatial != null || edit.Pointer != null || look.GpuFx)
        {
            FollowTrack plan;
            if (edit.Pointer is { } settings)
            {
                if (Pointer == null && settings.Mode != LensMode.Fixed)
                    throw new InvalidDataException("找不到与该素材匹配的 .cursor.json 或 .focus.json，请还原指针数据。");
                plan = prepared ?? Pointer?.For(edit) ?? new FollowTrack([], edit.Start, edit.Length, settings);
            }
            else
            {
                plan = new FollowTrack([], edit.Start, edit.Length, new PointerLook(LensMode.CursorOnly, Visible: false, Rings: false));
            }
            return EffectBridge.Create(plan, timelineStart,
                look.Exposure, look.Contrast, look.Saturation, look.Depth, look.FocusAngle,
                look.CropLeft, look.CropTop, look.CropRight, look.CropBottom, look.Finish, edit.Spatial, edit.Start, look.Background, edit.Regions, edit.Rotation,Width,Height,edit.Textures);
        }
        return null;
    }

    public MediaComposition Original(EditClip? cut = null, CanvasLook look = default, FollowTrack? prepared = null)
    {
        var view = new MediaComposition();
        view.Clips.Add(cut == null ? (look.GpuFx ? Extract(new(Guid.NewGuid(), Id, 0, Duration), true, 0, look) : Source.Clone()) : Extract(cut, true, 0, look, prepared));
        return view;
    }
}

public static partial class EditorMedia
{
    public static Task<byte[]> LensGallery(byte[] source, uint width, uint height, long ticks, CancellationToken token) =>
        Task.Run(() => ScreenOptics.Gallery(source, width, height, ticks, token), token);
    public static readonly (uint Start, uint End)[] Swatches =
    [
        (0x141720, 0x141720), (0x395CE0, 0x64DDE2), (0x5645AD, 0xF0A9CE), (0xFFB267, 0xF16D83),
        (0x0A5958, 0x8CDCB5), (0x111D43, 0x586AC5), (0xD4DCE7, 0xF8FAFF), (0xFFFFFF, 0xFFFFFF)
    ];

    public static CaptureSize Size(EditSnapshot edit, IReadOnlyDictionary<Guid, VideoAsset> files, int resolution)
    {
        var clip=edit.Clips[0];
        if(files[clip.SourceId].TitleCanvas!=null)
            clip=edit.Clips.FirstOrDefault(c=>files[c.SourceId].TitleCanvas==null)??clip;
        var source=files[clip.SourceId];
        var natural=source.TitleCanvas??new CaptureSize(source.Width,source.Height);
        return clip.Rotation?.SwapsAxes==true
            ?edit.Look.Output(natural.Height,natural.Width,resolution):edit.Look.Output(natural.Width,natural.Height,resolution);
    }

    // Only the live preview composition is mutable. The exporter builds its
    // own plan from the captured snapshot, so a slider cannot affect a render.
    public static bool UpdateEffectPreview(MediaComposition live, EditSnapshot before, EditSnapshot after)
    {
        if (before.Clips.Count!=1 || after.Clips.Count!=1 || live.Clips.Count!=1 ||
            before.Look!=after.Look || before.Sounds!=after.Sounds || !before.Layers.SequenceEqual(after.Layers))
            return false;
        var old=before.Clips[0]; var next=after.Clips[0];
        var effects=live.Clips[0].VideoEffectDefinitions;
        if(old.Regions!=null && next.Regions!=null && !old.SameRegions(next) &&
            old==(next with { Regions=old.Regions }) && effects.Count==1 &&
            effects[0].Properties.TryGetValue("regions",out var regions) && regions is RegionPlan regionPlan)
        {
            regionPlan.Items=next.Regions;
            return true;
        }
        if(old.Spatial==null || next.Spatial==null || old.SameSpatial(next) ||
            old != (next with { Spatial=old.Spatial })) return false;
        if(effects.Count!=1 || !effects[0].Properties.TryGetValue("spatial",out var control) || control is not SpatialPlan plan)
            return false;
        plan.Shots=next.Spatial;
        return true;
    }

    public static EditClip RunAt(EditSnapshot state, long at)
    {
        int index = state.Find(at);
        var part = state.Clips[index];
        if (part.Pointer == null) return part;
        for (int i = index - 1; i >= 0; i--)
        {
            var prior = state.Clips[i];
            if (prior.SourceId != part.SourceId || prior.Volume != part.Volume || !prior.SameRegions(part) || !prior.SameSpatial(part) || prior.Rotation!=part.Rotation || prior.Layout!=part.Layout || prior.Finish != part.Finish || !PointerLook.Same(prior.Pointer, part.Pointer) || prior.Start + prior.Length != part.Start) break;
            part = prior with { Length = prior.Length + part.Length };
        }
        for (int i = index + 1; i < state.Clips.Count; i++)
        {
            var next = state.Clips[i];
            if (part.SourceId != next.SourceId || part.Volume != next.Volume || !part.SameRegions(next) || !part.SameSpatial(next) || part.Rotation!=next.Rotation || part.Layout!=next.Layout || part.Finish != next.Finish || !PointerLook.Same(part.Pointer, next.Pointer) || part.Start + part.Length != next.Start) break;
            part = part with { Length = part.Length + next.Length };
        }
        return part;
    }

    private sealed record LensPlan(EditSnapshot State, Dictionary<Guid,FollowTrack> Tracks);
    private sealed class LensSlot { public volatile LensPlan? Current; }
    // Source maps have the lifetime of one composition. Retain one plan per map,
    // never the editor's undo stack. A seek does not rebuild any cursor springs.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IReadOnlyDictionary<Guid,VideoAsset>,LensSlot> Plans = new();
    private static LensPlan PreparePlan(EditSnapshot state, IReadOnlyDictionary<Guid,VideoAsset> files, CancellationToken token)
    {
        var slot = Plans.GetValue(files,static _ => new LensSlot());
        if (slot.Current is { } hit && ReferenceEquals(hit.State,state)) return hit;
        var tracks = new Dictionary<Guid,FollowTrack>();
        var clips = Consecutive(state).ToArray();
        for (int i = 0; i < clips.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var part = clips[i];
            if(part.Pointer==null)continue;
            var source=files[part.SourceId].Pointer;
            if(source==null && part.Pointer.Mode!=LensMode.Fixed)continue;
            var current=source?.For(part)??new FollowTrack([],part.Start,part.Length,part.Pointer);
            current.Prepare();
            if (i > 0 && clips[i-1] is { } prior && prior.SourceId == part.SourceId &&
                tracks.TryGetValue(prior.Id,out var previous))
                (tracks[prior.Id],current) = FollowTrack.Join(previous,current,i == clips.Length-1);
            tracks[part.Id] = current;
        }
        var result = new LensPlan(state,tracks);
        slot.Current = result;
        return result;
    }

    public static FollowTrack? LensFor(EditSnapshot state, IReadOnlyDictionary<Guid,VideoAsset> files, EditClip part)
        => part.Pointer == null ? null : PreparePlan(state,files,default).Tracks.GetValueOrDefault(part.Id);

    public static Task WarmLens(EditSnapshot state, IReadOnlyDictionary<Guid, VideoAsset> files, CancellationToken token)
        => !state.Clips.Any(c => c.Pointer != null) ? Task.CompletedTask :
            Task.Run(() => PreparePlan(state, files, token), token);

    private static IEnumerable<EditClip> Consecutive(EditSnapshot edit)
    {
        var prior = edit.Clips[0];
        foreach (var cut in edit.Clips.Skip(1))
        {
            if (prior.SourceId == cut.SourceId && prior.Volume == cut.Volume && prior.SameRegions(cut) && prior.SameSpatial(cut) && prior.Finish == cut.Finish && prior.Layout==cut.Layout && prior.Rotation==cut.Rotation && PointerLook.Same(prior.Pointer, cut.Pointer) && prior.Start + prior.Length == cut.Start)
                prior = prior with { Length = prior.Length + cut.Length };
            else { yield return prior; prior = cut; }
        }
        yield return prior;
    }

    public static MediaComposition Plain(EditSnapshot edit, IReadOnlyDictionary<Guid, VideoAsset> files, bool video = true,
        List<PreviewRun>? preview = null)
    {
        var sequence = new MediaComposition();
        TimeSpan delay = TimeSpan.Zero;
        long from=0;
        foreach (var cut in Consecutive(edit))
        {
            var clip = files[cut.SourceId].Extract(cut, video, EditSession.Ticks(delay), edit.Look, video ? LensFor(edit,files,cut) : null);
            if (preview!=null)
            {
                var fx=clip.VideoEffectDefinitions;
                preview.Add(new(files[cut.SourceId],from,cut.Start,EditSession.Ticks(delay),fx.Count==1 ? fx[0].Properties : null));
                from+=cut.Length;
            }
            sequence.Clips.Add(clip);
            delay += clip.TrimmedDuration;
        }
        return sequence;
    }

    public static async Task<MediaComposition> Compose(EditSnapshot edit, IReadOnlyDictionary<Guid, VideoAsset> files, CaptureSize size, List<PreviewRun>? preview=null,CaptureSize? previewSize=null,bool flatten=true)
    {
        // Plain already applies the pointer effect to the primary clip.
        // In a full-bleed preview it covers the entire canvas. Avoid a
        // backdrop decoder and an extra 4K overlay on every playback frame.
        // A full-bleed export can use the same single effect pass.
        bool overlay = edit.Look.Decorated || edit.Look.Padding > 0 ||
            (!flatten && preview==null && edit.Clips.Any(clip => clip.Pointer != null)) || edit.Clips.Any(clip =>
        {
            if(clip.Layout!=null || clip.Rotation?.SwapsAxes==true)return true;
            var a = files[clip.SourceId];
            return Math.Abs((double)a.Width / a.Height - (double)size.Width / size.Height) > .002;
        });
        if (!overlay) return Plain(edit, files,true,preview);
        var sequence = new MediaComposition();
        var layer = new MediaOverlayLayer();
        var decoration = edit.Look.Decorated||edit.Clips.Any(c=>c.Layout!=null) ? new MediaOverlayLayer() : null;
        var decorations = new List<(FrameRect Frame, TimeSpan Start, TimeSpan Duration, CanvasLook Style)>();
        var backgrounds = new List<(int Index,TimeSpan Duration)>();
        long from=0;
        TimeSpan delay = TimeSpan.Zero;
        foreach (var cut in Consecutive(edit))
        {
            var source = files[cut.SourceId];
            var clip = source.Extract(cut, timelineStart: EditSession.Ticks(delay), look: edit.Look, prepared: LensFor(edit,files,cut));
            var style=edit.Look.ForClip(cut);
            var rect = style.Frame(size, source.Width, source.Height,cut.Rotation);
            if(backgrounds.Count>0&&backgrounds[^1].Index==style.Background)
                backgrounds[^1]=(style.Background,backgrounds[^1].Duration+clip.TrimmedDuration);
            else backgrounds.Add((style.Background,clip.TrimmedDuration));
            if(preview!=null)
            {
                var fx=clip.VideoEffectDefinitions;
                preview.Add(new(source,from,cut.Start,EditSession.Ticks(delay),fx.Count==1?fx[0].Properties:null,previewSize is { } target ? style.Frame(target,source.Width,source.Height,cut.Rotation):rect,style));
                from+=cut.Length;
            }
            var track = new MediaOverlay(clip, new Rect(rect.X, rect.Y, rect.Width, rect.Height), 1)
            {
                AudioEnabled = source.HasAudio,
                Delay = delay
            };
            layer.Overlays.Add(track);
            if (decoration != null && style.Decorated)
            {
                if (decorations.Count > 0 && decorations[^1].Frame == rect && decorations[^1].Style==style &&
                    decorations[^1].Start+decorations[^1].Duration==delay)
                {
                    var previous = decorations[^1];
                    decorations[^1] = (rect, previous.Start, previous.Duration + clip.TrimmedDuration,style);
                }
                else decorations.Add((rect, delay, clip.TrimmedDuration,style));
            }
            delay += clip.TrimmedDuration;
        }
        foreach(var bg in backgrounds)sequence.Clips.Add(await Backdrop(size,bg.Index,bg.Duration));
        sequence.OverlayLayers.Add(layer);
        if (decoration != null && decorations.Count>0)
        {
            foreach (var (frame, start, duration,style) in decorations)
            {
                var file = await FrameDecoration.Get(style, size, frame);
                var overlayClip = await MediaClip.CreateFromImageFileAsync(file, duration);
                decoration.Overlays.Add(new MediaOverlay(overlayClip, new Rect(0, 0, size.Width, size.Height), 1)
                { Delay = start, AudioEnabled = false });
            }
            sequence.OverlayLayers.Add(decoration);
        }
        return sequence;
    }

    private static async Task<MediaClip> Backdrop(CaptureSize size, int index, TimeSpan duration)
    {
        var (a, b) = Swatches[index];
        string directory = Path.Combine(AppStorage.Home, "CanvasCache");
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, $"{size.Width}x{size.Height}-{a:X6}-{b:X6}.png");
        if (!File.Exists(path))
        {
            string tmp = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".png");
            try
            {
                byte[] pixels = await Task.Run(() => Ramp(size.Width, size.Height, a, b));
                using (var stream = File.Open(tmp, FileMode.CreateNew, FileAccess.ReadWrite))
                using (var random = stream.AsRandomAccessStream())
                {
                    var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, random);
                    encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, (uint)size.Width, (uint)size.Height, 96, 96, pixels);
                    await encoder.FlushAsync();
                }
                try { File.Move(tmp, path, false); }
                catch (IOException) when (File.Exists(path)) { }
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }
        return await MediaClip.CreateFromImageFileAsync(await StorageFile.GetFileFromPathAsync(path), duration);
    }

    internal static byte[] Ramp(int w, int h, uint a, uint b)
    {
        var pixels = new byte[checked(w * h * 4)];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float f = .5f * (x / (w - 1f) + y / (h - 1f));
                int i = (y * w + x) * 4;
                for (int channel = 0; channel < 3; channel++)
                {
                    int p = (int)(a >> (8 * channel)) & 255, q = (int)(b >> (8 * channel)) & 255;
                    pixels[i + channel] = (byte)MathF.Round(p + (q - p) * f);
                }
                pixels[i + 3] = 255;
            }
        return pixels;
    }

    public static bool RecordingActive => CaptureActivity.Active;

    public static async Task<string> Export(EditSnapshot edit, IReadOnlyDictionary<Guid, VideoAsset> files,
        int resolution, int fps, string directory, string title, IProgress<double>? progress, CancellationToken token,
        IReadOnlyDictionary<Guid, StudioTrack>? tracks = null, ExportCodec codec = ExportCodec.H264,bool accelerate=true,IProgress<string>? status=null,bool vendor=false,
        Func<Task>? beforeEncoding=null,RenderOptions? cache=null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(fps);
        token.ThrowIfCancellationRequested();
        string extension = codec == ExportCodec.Audio ? ".m4a" : ".mp4";
        Directory.CreateDirectory(directory);
        string tmp = Path.Combine(directory, $".baicut-{Guid.NewGuid():N}.partial{extension}");
        title = string.Concat(title.Split(Path.GetInvalidFileNameChars())).Trim().TrimEnd('.');
        if (title.Length > 100) title = title[..100];
        if (title.Length == 0) title = "BaiCut";
        var receipt = ExportReceipts.GetValue(edit,static _ => new ExportReceipt());
        var request = new ExportSettings(resolution,fps,codec);
        var previous = Volatile.Read(ref receipt.Last);
        if(accelerate && previous!=null)status?.Report("核对上次成片");
        if (accelerate && previous != null && previous.Matches(request,files,tracks) &&
            await previous.CopyToAsync(tmp,progress,token))
        {
            try
            {
                token.ThrowIfCancellationRequested();
                status?.Report("复用成片");
                var copy = Publish(tmp,directory,title,extension);
                Volatile.Write(ref receipt.Last,previous.WithOutput(copy));
                return copy;
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }
        var inputs = CaptureInputs(edit,files,tracks);
        var size = Size(edit, files, resolution);
        var first=files[edit.Clips[0].SourceId];
        if(accelerate && codec!=ExportCodec.Audio && inputs is {Length:1} &&
            ExportPlan.Identity(edit,first.Id,first.Duration) &&
            await Task.Run(()=>MatchesOriginal(first,size,request),token))
        {
            status?.Report("原画直出");
            var original=new CompletedExport(request,inputs,inputs[0].File);
            if(await original.CopyToAsync(tmp,progress,token))
            {
                try
                {
                    token.ThrowIfCancellationRequested();
                    var output=Publish(tmp,directory,title,extension);
                    Volatile.Write(ref receipt.Last,original.WithOutput(output));
                    return output;
                }
                finally{if(File.Exists(tmp))File.Delete(tmp);}
            }
        }
        if(accelerate && codec!=ExportCodec.Audio)
        {
            try
            {
                bool encoded=await CopyPictures(edit,files,tracks,first,size,request,tmp,progress,status,token);
                // Packet copies never compete for the video engine. Defer only encodes.
                if(!encoded)
                {
                    if(beforeEncoding!=null && RecordingActive)await beforeEncoding();
                    token.ThrowIfCancellationRequested();
                    if(cache!=null && edit.Duration>=2*RenderSlice.Span && !RecordingActive)
                        encoded=await ExportPrepared(edit,files,tracks,size,request,tmp,progress,status,token,cache);
                    if(!encoded)encoded=await DirectExport(edit,files,tracks,size,request,tmp,progress,status,token);
                }
                if (!encoded && vendor && ClipRenderer.VendorToolsAvailable && !RecordingActive)
                {
                    try
                    {
                        encoded=await Task.Run(()=>VendorCut(first,edit,size,request,tmp,progress,status,token),token);
                    }
                    catch(Exception e)when(!token.IsCancellationRequested && e is not (OutOfMemoryException or OperationCanceledException))
                    {encoded=false;}
                }
                token.ThrowIfCancellationRequested();
                if(encoded)
                {
                    var cutOutput=Publish(tmp,directory,title,extension);
                    if(inputs!=null && FileVersion.Read(cutOutput) is { } fresh)
                        Volatile.Write(ref receipt.Last,new CompletedExport(request,inputs,fresh));
                    return cutOutput;
                }
            }
            finally{if(File.Exists(tmp))File.Delete(tmp);}
        }
        if (!accelerate && codec!=ExportCodec.Audio && beforeEncoding!=null && RecordingActive)
            await beforeEncoding();
        token.ThrowIfCancellationRequested();
        if (codec != ExportCodec.Audio) await WarmLens(edit, files, token);
        var sequence = codec == ExportCodec.Audio ? Plain(edit, files, false) : await Compose(edit, files, size,flatten:accelerate);
        await StudioTrack.Attach(sequence, edit, size, tracks, codec == ExportCodec.Audio,
            portraitClock:codec==ExportCodec.Audio?null:PortraitTiming(edit,files));
        bool hasSfx = await InteractionAudio.AttachAsync(sequence, edit, files, token);
        if(edit.Sounds.Adaptive)
            await AudioCalibration.Attach(sequence,edit,files,tracks,token);
        bool audio = hasSfx || edit.Clips.Any(c => files[c.SourceId].HasAudio) ||
            edit.Layers.Any(c => tracks != null && tracks.TryGetValue(c.MediaId, out var t) && t.HasAudio);
        var profile = codec == ExportCodec.Hevc ? MediaEncodingProfile.CreateHevc(VideoEncodingQuality.HD1080p) : MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD1080p);
        profile.Video.Width = (uint)size.Width;
        profile.Video.Height = (uint)size.Height;
        profile.Video.FrameRate.Numerator = (uint)fps;
        profile.Video.FrameRate.Denominator = 1;
        profile.Video.PixelAspectRatio.Numerator = 1;
        profile.Video.PixelAspectRatio.Denominator = 1;
        profile.Video.Bitrate = (uint)Math.Clamp((long)size.Width * size.Height * fps / 9, 1_500_000L, 56_000_000L);
        if (!audio) profile.Audio = null;
        if (codec == ExportCodec.Audio)
        {
            if (!audio) throw new InvalidOperationException("当前范围没有音轨。");
            profile = MediaEncodingProfile.CreateM4a(AudioEncodingQuality.High);
        }
        var cueAssets = new List<string>();
        try
        {
            if (codec != ExportCodec.Audio)
            {
                await CaptionRenderer.Attach(sequence, edit, size, cueAssets, token);
                await CaptionRenderer.AttachCards(sequence, edit, size, cueAssets, token);
                await CaptionRenderer.AttachDialogue(sequence, edit, size, cueAssets, token);
                await KeyboardHintRenderer.Attach(sequence, edit, files, size, cueAssets, token);
            }
            if(!accelerate || codec==ExportCodec.Audio ||
                !await Accelerate(sequence,profile,tmp,edit,first,progress,token,status))
            {
                token.ThrowIfCancellationRequested();
                status?.Report(codec==ExportCodec.Audio?"导出音频":"系统兼容编码");
                using (File.Open(tmp, FileMode.CreateNew)) { }
                var target = await StorageFile.GetFileFromPathAsync(tmp);
                var render = sequence.RenderToFileAsync(target, MediaTrimmingPreference.Precise, profile);
                var outcome = await render.AsTask(token, progress);
                if (outcome != TranscodeFailureReason.None) throw new InvalidOperationException($"无法完成视频编码，原因 {outcome}。");
            }
            if (new FileInfo(tmp).Length < 256) throw new IOException("导出文件内容无效。");
            token.ThrowIfCancellationRequested();
            var output = Publish(tmp,directory,title,extension);
            if (inputs != null && FileVersion.Read(output) is { } version)
                Volatile.Write(ref receipt.Last,new CompletedExport(request,inputs,version));
            return output;
        }
        finally
        {
            foreach (string cue in cueAssets)
            {
                try { File.Delete(cue); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }
}

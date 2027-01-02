using BaiCut.Core;
using Windows.Foundation;
using Windows.Media.Editing;
using Windows.Storage;

namespace BaiCut.Media.Windows;

public enum ExportCodec { H264, Hevc, Audio }

/// <summary>Read-only layer asset. Timing and visual transforms live in the edit snapshot.</summary>
public sealed class StudioTrack
{
    private readonly StorageFile _file;
    private readonly BackgroundAudioTrack? _audio;
    private readonly MediaClip? _video;
    public string Source { get; }
    public long Duration { get; }
    public LayerType Kind { get; }
    public bool HasAudio { get; }
    private readonly int _width, _height;
    public int Width=>_width;
    public int Height=>_height;
    public long SourcePixels=>(long)_width*_height;
    public bool CanPlayPlane=>_video!=null && LocalFrames.IsMovie(Source);
    public VideoAsset AngleSource(Guid id)=>PreviewAsset(id)??throw new InvalidDataException("需要视频素材。");
    internal bool HighResolution=>_video!=null && (long)_width*_height>2560*1440;
    private VideoAsset? _preview;
    internal VideoAsset? PreviewAsset(Guid id)
    {
        if(_video==null)return null;
        var prior=_preview;
        return prior?.Id==id?prior:_preview=new VideoAsset(id,Source,_video);
    }

    private StudioTrack(StorageFile file, LayerType kind, BackgroundAudioTrack? audio, MediaClip? video, int width, int height)
    {
        _file = file;
        Source = file.Path;
        HasAudio = audio != null || (video?.EmbeddedAudioTracks.Count ?? 0) > 0;
        Kind = kind;
        _audio = audio;
        _video = video;
        _width = Math.Max(2, width);
        _height = Math.Max(2, height);
        Duration = kind == LayerType.Photo ? long.MaxValue : EditSession.Ticks(audio?.OriginalDuration ?? video!.OriginalDuration);
        if (Duration < 1) throw new InvalidDataException("图层素材为空。");
    }

    public static async Task<StudioTrack> Load(string path, LayerType kind)
    {
        var file = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(path));
        if(kind==LayerType.Audio&&PhoneInput.VideoExtensions.Contains(Path.GetExtension(path),StringComparer.OrdinalIgnoreCase))
        {
            // WinRT rejects video files in BackgroundAudioTrack.CreateFromFileAsync.
            // Reference the embedded track, keeping the original media read-only.
            ProductionCapture.PrepareReader(path);
            var clip=await MediaClip.CreateFromFileAsync(file);
            if(clip.EmbeddedAudioTracks.Count==0)throw new InvalidDataException("原片不包含可用音轨。");
            return new StudioTrack(file,kind,BackgroundAudioTrack.CreateFromEmbeddedAudioTrack(clip.EmbeddedAudioTracks[0]),null,0,0);
        }
        if (kind is LayerType.Audio or LayerType.Narration or LayerType.Mic or LayerType.SystemSound)
            return new StudioTrack(file, kind, await BackgroundAudioTrack.CreateFromFileAsync(file), null, 0, 0);
        if (kind == LayerType.Photo)
        {
            var props = await file.Properties.GetImagePropertiesAsync();
            if (props.Width == 0 || props.Height == 0) throw new InvalidDataException("图片格式不可用。");
            return new StudioTrack(file, kind, null, null, (int)props.Width, (int)props.Height);
        }
        ProductionCapture.PrepareReader(path);
        var source = await MediaClip.CreateFromFileAsync(file);
        var video = source.GetVideoEncodingProperties();
        return new StudioTrack(file, kind, null, source, (int)video.Width, (int)video.Height);
    }

    public FrameRect Frame(LayerClip cut, CaptureSize size,double zoom=1)
    {
        if(cut.Portrait is {} style)return style.Layout(cut,size.Width,size.Height,_width,_height,zoom).Aperture;
        return PortraitStyle.Unframed(cut,size,_width,_height);
    }

    private void Reframe(MediaClip clip,LayerClip? layer,long delay)
    {
        if(layer==null||layer.Rotation==null&&layer.Framing is not { Zoom: >100 })return;
        var crop=(layer.Framing??VideoFraming.Default).Bounds;
        var fixedView=new FollowTrack([],0,layer.Length,new PointerLook(LensMode.CursorOnly,Visible:false,Rings:false));
        clip.VideoEffectDefinitions.Add(EffectBridge.Create(fixedView,delay,cropLeft:crop.Left,cropTop:crop.Top,
            cropRight:crop.Right,cropBottom:crop.Bottom,rotation:layer.Rotation,sourceWidth:_width,sourceHeight:_height));
    }

    public MediaComposition VideoOnly(LayerClip? layer=null)
    {
        if (_video == null) throw new InvalidOperationException("该轨道没有视频。");
        var view = new MediaComposition();
        var clip=_video.Clone();
        Reframe(clip,layer,0);
        view.Clips.Add(clip);
        return view;
    }

    public static async Task Attach(MediaComposition sequence, EditSnapshot edit, CaptureSize size,
        IReadOnlyDictionary<Guid, StudioTrack>? assets, bool audioOnly = false,bool separateVideo=false,PortraitClock? portraitClock=null)
    {
        foreach (var item in LayerLanes.PlaybackRuns(edit.Layers))
        {
            if(separateVideo && item.Kind==LayerType.Video)continue;
            if (assets == null || !assets.TryGetValue(item.MediaId, out var asset) || asset.Kind != item.Kind)
                throw new InvalidDataException("找不到工程使用的音频或画中画文件。");
            if (audioOnly && (!asset.HasAudio || item.Volume == 0)) continue;
            var cut = item.Intersect(0, edit.Duration);
            if (cut == null) continue;
            long amount = Math.Min(cut.Length, asset.Duration - cut.Offset);
            if (amount <= 0) continue;
            var duration = EditSession.Time(amount);
            var start = EditSession.Time(cut.Start);
            var offset = EditSession.Time(cut.Offset);
            if (asset._audio is { } source)
            {
                var track = source.Clone();
                track.Delay = start;
                track.TrimTimeFromStart = offset;
                if (track.OriginalDuration > offset + duration) track.TrimTimeFromEnd = track.OriginalDuration - offset - duration;
                track.Volume = cut.Volume;
                sequence.BackgroundAudioTracks.Add(track);
                continue;
            }
            if(item.Kind==LayerType.Photo && cut.Animation is { } animation)
            {
                var picture=new MediaOverlayLayer();
                var box=asset.Frame(cut,size);
                long end=cut.Start+amount;
                for(long at=cut.Start;at<end;)
                {
                    var pose=animation.At(cut,at,size,box);
                    long next=Math.Min(end,pose.Next);
                    if(end-next<1000)next=end;
                    var r=pose.Box;
                    if(pose.Opacity>0 && r.X<size.Width && r.Y<size.Height && r.X+r.Width>0 && r.Y+r.Height>0)
                    {
                        var begin=EditSession.Time(at);
                        var tile=await MediaClip.CreateFromImageFileAsync(asset._file,EditSession.Time(next)-begin);
                        picture.Overlays.Add(new MediaOverlay(tile,new Rect(r.X,r.Y,r.Width,r.Height),pose.Opacity)
                            {Delay=begin,AudioEnabled=false});
                    }
                    at=next;
                }
                if(picture.Overlays.Count>0)sequence.OverlayLayers.Add(picture);
                continue;
            }
            MediaClip clip;
            if (item.Kind == LayerType.Photo) clip = await MediaClip.CreateFromImageFileAsync(asset._file, duration);
            else
            {
                clip = asset._video!.Clone();
                clip.TrimTimeFromStart = offset;
                if (clip.OriginalDuration > offset + duration) clip.TrimTimeFromEnd = clip.OriginalDuration - offset - duration;
                clip.Volume = cut.Volume;
                if (!audioOnly && cut.Portrait==null) asset.Reframe(clip,cut,cut.Start);
            }
            var fit = asset.Frame(cut, size);
            bool masked=!audioOnly&&cut.Portrait!=null;
            var layer=masked?new MediaOverlayLayer(EffectBridge.Portrait(
                new(cut,asset.Width,asset.Height,portraitClock))):new MediaOverlayLayer();
            layer.Overlays.Add(new MediaOverlay(clip, new Rect(fit.X, fit.Y, fit.Width, fit.Height), masked?1:cut.Opacity / 100d)
            {
                Delay = start,
                AudioEnabled = asset.HasAudio && cut.Volume > 0
            });
            sequence.OverlayLayers.Add(layer);
        }
    }
}

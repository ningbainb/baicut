using System.Text.Json;
using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml.Controls;
using Windows.Media.Editing;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private static string ProjectMediaFolder(string folder)
    {
        string path = Path.Combine(folder, "BaiCut 素材");
        Directory.CreateDirectory(path);
        return path;
    }

    private async Task ConfirmMediaAsync(string title, string message, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (_dialog || _closed || Program.Inspect != null) throw new InvalidOperationException(Ui("请返回编辑器确认操作。"));
        _dialog = true;
        try
        {
            var ask = new ContentDialog { Title = title, Content = message, XamlRoot = _root.XamlRoot,
                PrimaryButtonText = Ui("允许这一次"), CloseButtonText = Ui("取消"), DefaultButton = ContentDialogButton.Close };
            if (await ask.ShowAsync().AsTask(token) != ContentDialogResult.Primary) throw new InvalidOperationException(Ui("用户取消了操作。"));
        }
        finally { _dialog = false; }
    }

    private static async Task<VideoAsset> BlackClipAsync(string folder, long length, VideoAsset source, CancellationToken token)
    {
        var id = Guid.NewGuid().ToString("N");
        var dir = await StorageFolder.GetFolderFromPathAsync(ProjectMediaFolder(folder));
        var file = await dir.CreateFileAsync("黑场-" + id + ".mp4", CreationCollisionOption.FailIfExists);
        try
        {
            var composition = new MediaComposition();
            composition.Clips.Add(MediaClip.CreateFromColor(Microsoft.UI.Colors.Black,EditSession.Time(length)));
            var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD720p);
            var size = CaptureSize.FromSource(source.Width,source.Height,720);
            profile.Video.Width = (uint)size.Width; profile.Video.Height = (uint)size.Height;
            profile.Video.Bitrate = 300000;
            profile.Audio = null;
            var error = await composition.RenderToFileAsync(file,MediaTrimmingPreference.Precise,profile).AsTask(token);
            if (error != TranscodeFailureReason.None) throw new InvalidOperationException(Ui("无法生成黑场。"));
            token.ThrowIfCancellationRequested();
            return await VideoAsset.Load(file.Path,titleCanvas:source.TitleCanvas??new CaptureSize(source.Width,source.Height));
        }
        catch { try { File.Delete(file.Path); } catch (IOException) { } throw; }
    }

    private static byte[] SynthesizeEvents(JsonElement p)
    {
        if (!p.TryGetProperty("events",out var list) || list.ValueKind != JsonValueKind.Array || list.GetArrayLength() is < 1 or > 64)
            throw new InvalidDataException(Ui("一次需要 1 至 64 个操作音效事件。"));
        var cues = new List<InteractionCue>();
        foreach (var item in list.EnumerateArray())
        {
            var kind = item.GetProperty("type").GetString() switch
            {
                "click" or "press" => InteractionCueKind.Click,
                "push" or "glyph" => InteractionCueKind.MotionPush,
                "release" => InteractionCueKind.MotionRelease,
                _ => throw new InvalidDataException(Ui("支持 click、push 和 release 三种音效。"))
            };
            double at = item.GetProperty("at").GetDouble();
            double gain = item.TryGetProperty("volume",out var v) ? v.GetDouble() : 1;
            if (!double.IsFinite(at) || at is < 0 or > 30 || !double.IsFinite(gain) || gain is < 0 or > 1.5)
                throw new InvalidDataException(Ui("音效时刻或音量无效。"));
            cues.Add(new((long)Math.Round(at * 90000),kind,gain));
        }
        return InteractionSoundSynth.RenderWav(cues.Max(c=>c.Tick) + 63000,cues,new(true,true)) ??
            throw new InvalidDataException(Ui("没有可生成的音效。"));
    }

    private async Task<StudioTrack> AcquireTrackAsync(string method,JsonElement p,string folder,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var kind = method switch
        {
            "sound_create" or "sound_download" => LayerType.Audio,
            "image_download" => LayerType.Photo,
            _ => p.TryGetProperty("kind",out var k) ? k.GetString() switch
            {
                "audio" => LayerType.Audio, "image" or "photo" => LayerType.Photo, "video" => LayerType.Video,
                _ => throw new InvalidDataException(Ui("请选择 audio、image 或 video。"))
            } : LayerType.Video
        };
        string name = Guid.NewGuid().ToString("N");
        string directory = ProjectMediaFolder(folder);
        string path;
        if (method == "sound_create")
        {
            byte[] data = await Task.Run(()=>SynthesizeEvents(p),token);
            path = Path.Combine(directory, "操作音效-" + name + ".wav");
            await File.WriteAllBytesAsync(path,data,token);
        }
        else if (method == "media_import")
        {
            if (_dialog || _closed || Program.Inspect != null) throw new InvalidOperationException(Ui("需由用户选择本地文件。"));
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.VideosLibrary };
            WinRT.Interop.InitializeWithWindow.Initialize(picker,_hwnd);
            string[] formats = kind switch
            {
                LayerType.Audio => [".wav",".m4a",".mp3",".aac",".flac"],
                LayerType.Photo => [".png",".jpg",".jpeg",".webp",".bmp"],
                _ => Formats
            };
            foreach (var ext in formats) picker.FileTypeFilter.Add(ext);
            StorageFile? selected;
            _dialog = true;
            try { selected = await picker.PickSingleFileAsync().AsTask(token); }
            finally { _dialog = false; }
            if (selected == null) throw new InvalidOperationException(Ui("用户取消了导入。"));
            var target = await StorageFolder.GetFolderFromPathAsync(directory);
            var owned = await selected.CopyAsync(target,name + selected.FileType,NameCollisionOption.FailIfExists).AsTask(token);
            path = owned.Path;
        }
        else
        {
            string Read(string key) => p.TryGetProperty(key,out var el) ? el.GetString() ?? "" : "";
            var remote = RemoteMedia.Parse(Read("url"),Read("sourceURL"),Read("licenseURL"),kind == LayerType.Audio);
            await ConfirmMediaAsync(Ui("下载素材到本机"),remote.Confirmation,token);
            path = await remote.FetchAsync(directory,name,token);
        }
        try
        {
            token.ThrowIfCancellationRequested();
            return await StudioTrack.Load(path,kind);
        }
        catch { try { File.Delete(path); } catch (IOException) { } throw; }
    }
}

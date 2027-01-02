using System.Diagnostics;
using System.Text.Json;
using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using EditorPicker = Windows.Storage.Pickers.FileOpenPicker;
using DirectoryPicker = Windows.Storage.Pickers.FolderPicker;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private sealed record FileRef(Guid Id, string Path, long Length, bool WithCursor = false)
    {
        [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public CaptureSize? TitleCanvas {get;init;}
    }
    private sealed record LibraryItem(Guid Id,string Path,LayerType Kind);
    private readonly HashSet<Guid> _importedMedia = [];
    private sealed record ProjectFile(int Schema, string Name, FileRef[] Assets, EditClip[] Clips, CanvasLook Canvas,
        EditorMark[] Marks, long Position, int Selected, LayerReference[]? Layers = null, CaptionCue[]? Dialogue = null,
        SubtitleLook? Typography = null, bool SubtitlesVisible = true, InteractionSoundLook? Sounds = null, KeyboardHintLook? Keys = null, LibraryItem[]? Library = null)
    {
        [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public ProjectSetup? Setup {get;init;}
        [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public string[]? Pictures {get;init;}
    }
    private CancellationTokenSource? _exportCancel;
    private sealed class ExportStage(Action<string> show) : IProgress<string>
    {
        private string _name = Ui("准备合成");
        private readonly IProgress<string> _ui = new Progress<string>(show);
        public string Name => Volatile.Read(ref _name);
        public void Report(string value)
        {
            Volatile.Write(ref _name, value);
            _ui.Report(value);
        }
    }
    private long _metadataRevision;
    private bool _editedMetadata;
    private bool _metadataChange
    {
        get=>_editedMetadata;
        set{if(value)_metadataRevision++;_editedMetadata=value;}
    }
    private int _schema;
    private DateTime _lastWrite;
    private static readonly string[] Formats=PhoneInput.VideoExtensions.ToArray();
    private static string ProjectHome => AppStorage.Home;
    private static string RecentPath => Path.Combine(ProjectHome, "last-project.txt");

    private async Task ChooseFiles(bool append)
    {
        if (_loading || _dialog || _closed) return;
        _dialog = true;
        PausePlayback();
        IReadOnlyList<StorageFile>? files = null;
        try
        {
            var picker = new EditorPicker { SuggestedStartLocation = PickerLocationId.VideosLibrary };
            WinRT.Interop.InitializeWithWindow.Initialize(picker, _hwnd);
            foreach (var ext in Formats.Concat(Photos)) picker.FileTypeFilter.Add(ext);
            picker.FileTypeFilter.Add(".json");
            files = await picker.PickMultipleFilesAsync();
        }
        catch (Exception ex) { Notify(ex.Message); }
        finally { _dialog = false; }
        if(files==null || files.Count==0)return;
        if(files.Any(NeedsLocalCopy))await NewCatalogProject(true,append && Ready,files);
        else await ImportMany(files.Select(f=>f.Path).ToArray(),append,appendProject:append);
    }

    private async Task ImportMany(string[] files, bool append = true, bool appendProject = false)
    {
        if (_loading || _closed || _dialog || files.Length == 0) return;
        ReturnToEdit();
        bool project = files.Length == 1 && files[0].EndsWith(".json", StringComparison.OrdinalIgnoreCase);
        bool firstMedia=!project&&EmptyProject;
        if (!project && files.Any(file => !Photos.Contains(Path.GetExtension(file),StringComparer.OrdinalIgnoreCase)&&!Formats.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase)))
        {
            Notify(Ui("请选择视频、图片，或单独打开一个 BaiCut 工程。")); return;
        }
        bool merge = project && appendProject && _session != null;
        if (merge && (_clipLocked || _cueLocked || Working)) { Notify(Ui("请先结束助手操作并解锁画面轨与字幕轨。")); return; }
        if (!merge && (project || !append) && !await CanLeave()) return;
        PausePlayback();
        _loading = true;
        UpdateEditor();
        try
        {
            if (project)
            {
                string chosen = files[0];
                if (IsDogProject(chosen))
                {
                    string? target = await ChooseDestinationForDog(chosen);
                    if (target == null) return;
                    chosen = await ConvertDogProject(chosen,target,CancellationToken.None);
                }
                await LoadProject(chosen,merge);
            }
            else
            {
                var incoming = new List<VideoAsset>();
                if ((append ? _assets.Count : 0) + files.Length > 512) throw new InvalidDataException(Ui("单个工程最多 512 份视频素材。"));
                var generated=new List<string>();
                try
                {
                foreach (var path in files)
                {
                    if(Photos.Contains(Path.GetExtension(path),StringComparer.OrdinalIgnoreCase))
                    {
                        var dir=firstMedia||append&&_project!=null?ProjectMediaFolder(Path.GetDirectoryName(_project!)!):
                            Path.Combine(RecorderSettings.DefaultFolder(),Ui("图片片段"));
                        var still=await StillMaker.MakeAsync(path,dir,_thumbCancel.Token);
                        incoming.Add(still);generated.Add(still.Path);continue;
                    }
                    var existing = _assets.Values.Concat(incoming).FirstOrDefault(a => string.Equals(a.Path, path, StringComparison.OrdinalIgnoreCase));
                    incoming.Add(existing ?? await VideoAsset.Load(path));
                    if (_closed) return;
                }
                }
                catch
                {
                    foreach(var file in generated)try{File.Delete(file);}catch(IOException){ }
                    throw;
                }
                if(!firstMedia&&(!append || _session == null))
                {
                    ResetConversation();
                    StopRender();ResetThumbnails(); _assets.Clear(); _clicks.Clear(); _paths.Clear(); _tracks.Clear(); _importedMedia.Clear(); _project = null; _projectSetup=null; _session = null; _position = 0;
                    _compareOriginal = false;
                    if (_compareKey != null) { _compareKey.Background = ColorOf(Chrome); _compareKey.Content = Copy(Ui("对比"), 11, Sub, 600); }
                    _compareBadge.Visibility = Visibility.Collapsed;
                    _name = Path.GetFileNameWithoutExtension(incoming[0].Path);
                    _folder = Path.GetDirectoryName(incoming[0].Path)!;
                    _metadataChange = false;
                    ResetScale();
                    _tab = Inspector.Canvas; _shelf = Inspector.Library;
                }
                foreach (var source in incoming)
                {
                    var fresh=_assets.TryAdd(source.Id,source);
                    var marks=fresh?ReadMarkers(source):null;
                    if(fresh)ReadFocus(source);
                    if (_session == null)
                    {
                        _session = firstMedia?_projectSetup!.Value.Begin(source.Id,source.Duration,source.Pointer?.Default,marks):
                            new EditSession(source.Id, source.Duration, source.Pointer?.Default,marks);
                        if (source.Pointer?.HasPath == true) _tab = Inspector.Pointer;
                        _savedState=firstMedia||_autoSave && Program.Inspect==null?null:_session.Current;
                        _autoSaved=false;
                    }
                    else
                    {
                        _position = _session.Current.Duration;
                        _session.Append(source.Id, source.Duration, source.Pointer?.Default,marks);
                    }
                    await ReadCameraTrack(source, _position);
                }
            }
            if (_closed) return;
            CloseCatalog();
            _loading = false;
            if(EmptyProject)
            {
                UpdateEditor();RefreshShelf();RefreshChat();return;
            }
            if(firstMedia&&_autoSave&&Program.Inspect==null)
            {
                try{await SaveSnapshot(null,true);}catch(Exception ex){Notify(Ui("首次自动保存失败。")+ex.Message);}
            }
            if(!merge) LoadProjectConversation();
            else Notify(Ui("已追加工程，保留当前工程的画布、字幕样式和声音设置。"));
            UpdateEditor();
            RefreshChat();
            FollowCursor();
            await RebuildPreview();
            foreach (var asset in _assets.Values) StartThumbnails(asset);
            if (Program.Inspect == null) OfferEditorTour();
            if (!project && _autoSubtitles && _session != null && Edit.Clips.Count == 1 && Edit.Dialogue.Cues.Count == 0 &&
                Program.Inspect == null && _assets[Edit.Clips[0].SourceId].HasAudio)
            {
                SwitchTab(Inspector.Captions);
                _ = Recognize();
            }
        }
        catch (Exception ex)
        {
            Program.Trace(ex.ToString());
            Notify(Ui("打开失败。") + ex.Message);
        }
        finally
        {
            if (_loading && !_closed) { _loading = false; UpdateEditor(); }
        }
    }

    private async Task ReadCameraTrack(VideoAsset source, long at)
    {
        string video=Path.ChangeExtension(source.Path,".camera.mov");
        if(!File.Exists(video))video=Path.ChangeExtension(source.Path,".camera.mp4");
        string json = Path.ChangeExtension(source.Path, ".camera.json");
        try
        {
            if (!File.Exists(json) || !File.Exists(video) || new FileInfo(json).Length > 2048 ||
                File.GetAttributes(video).HasFlag(System.IO.FileAttributes.ReparsePoint) ||
                File.GetAttributes(json).HasFlag(System.IO.FileAttributes.ReparsePoint) || Edit.Layers.Count >= 2048 || Edit.Layers.Select(x => x.MediaId).Distinct().Count() >= 120) return;
            var data = JsonSerializer.Deserialize<CameraSync>(await File.ReadAllTextAsync(json), JsonSerializerOptions.Web);
            if (data is not { Offset: >= 0, ScreenLength: > 0 } || Math.Abs(data.ScreenLength - source.Duration) > 9000) return;
            var camera = await StudioTrack.Load(video, LayerType.Video);
            var length = Math.Min(source.Duration, camera.Duration - data.Offset);
            if (length < 3000 || _closed) return;
            var id = Guid.NewGuid();
            _tracks[id] = camera;
            _session!.SetLayer(new LayerClip(id, LayerType.Video, at, length, data.Offset, 0, 29, 96, 47)
                { Portrait=PortraitStyle.Recorded(data.Shape,data.Background) });
            _chosenLayer = id;
            _tab = Inspector.Layers;
        }
        catch (Exception) { Notify(Ui("摄像头文件无法叠加，已打开录屏。")); }
    }

    private List<EditorMark> ReadMarkers(VideoAsset asset)
    {
        var marks=new List<EditorMark>();
        string file = Path.ChangeExtension(asset.Path, ".markers.txt");
        try
        {
            if (!File.Exists(file) || new FileInfo(file).Length > 1024 * 1024) return marks;
            foreach (string line in File.ReadLines(file).Take(2000))
            {
                if (TimeSpan.TryParse(line.Split(' ')[0], out var t))
                {
                    long stamp = EditSession.Ticks(t);
                    if (stamp >= 0 && stamp < asset.Duration && marks.Count+_marks.Count<MarkerTrack.Limit) marks.Add(new(asset.Id, stamp));
                }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return marks;
    }

    private static string SafeName(string name)
    {
        string clean = string.Concat(name.Split(Path.GetInvalidFileNameChars())).Trim().TrimEnd('.');
        return clean.Length == 0 ? "BaiCut" : clean[..Math.Min(85, clean.Length)];
    }

    private async Task<bool> SaveProject(bool saveAs = false)
    {
        if (!Ready || _dialog) return false;
        try
        {
            var path = saveAs ? null : _project;
            if (path == null)
            {
                _dialog = true;
                var picker = new FileSavePicker { SuggestedFileName = SafeName(_name) + ".baicut", SuggestedStartLocation = PickerLocationId.VideosLibrary };
                WinRT.Interop.InitializeWithWindow.Initialize(picker, _hwnd);
                picker.FileTypeChoices.Add(Ui("BaiCut 剪辑工程"), new List<string> { ".json" });
                var file = await picker.PickSaveFileAsync();
                if (file == null) return false;
                path = file.Path;
                if (IsDogProject(path)) throw new InvalidDataException(Ui("请另选目录保存，保留原始 Mac 工程。"));
                if (!path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException(Ui("请选择 JSON 工程文件。"));
            }
            _dialog = true;
            await Persist(path);
            Notify(Ui("工程已保存，原视频请留在原位。"));
            return true;
        }
        catch (Exception ex) { Notify(Ui("无法保存工程。") + ex.Message); return false; }
        finally { _dialog = false; }
    }

    private readonly SemaphoreSlim _writeGate=new(1,1);

    private async Task Persist(string path)
    {
        if(!await SaveSnapshot(path,false))throw new IOException(Ui("工程在保存期间发生变化，请重试。"));
    }

    // Manual save, autosave and a final flush all commit through this gate.
    // The serializer sees a detached manifest, never the live editor collections.
    private async Task<bool> SaveSnapshot(string? destination,bool automatic)
    {
        var owner=_session;
        if(owner==null || _closed)return false;
        await _writeGate.WaitAsync();
        try
        {
            if(!ReferenceEquals(owner,_session) || _closed || _loading)return false;
            if(automatic && !Dirty)return true;
            var snapshot=Edit;
            long metadata=_metadataRevision;
            bool first=automatic && _project==null;
            string path=destination??_project??AutomaticPath();
            string folder=Path.GetDirectoryName(path)!;
            string tmp=Path.Combine(folder,$".{Guid.NewGuid():N}.tmp");
            bool same=string.Equals(path,_project,StringComparison.OrdinalIgnoreCase);
            int previous=same?_schema:0;
            DateTime expected=_lastWrite;
            var file=DescribeProject(folder,Math.Max(1,previous));
            if(automatic)_status.Text=Ui("正在自动保存…");
            try
            {
                await Task.Run(()=>
                {
                    if(first)Directory.CreateDirectory(folder);
                    var bytes=EncodeProject(file);
                    using var output=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                    output.Write(bytes);
#if BAICUT_DIAGNOSTICS
                    _beforeProjectFlush?.Invoke();
#endif
                    output.Flush(true);
                });
                if(_closed || !ReferenceEquals(_session,owner) || _loading)return false;
                if(automatic && (!_autoSave || !Dirty))return !Dirty;
                if(same)
                {
                    var info=new FileInfo(path);
                    if(!info.Exists || info.LastWriteTimeUtc!=expected || info.Attributes.HasFlag(System.IO.FileAttributes.ReparsePoint))
                        throw new IOException(Ui("工程已移动或被其他窗口修改，请按 Ctrl+Shift+S 另存。"));
                    string? backup=previous!=0 && previous<file.Schema?
                        Path.Combine(folder,Path.GetFileNameWithoutExtension(path)+$".v{previous}-{DateTime.Now:yyyyMMdd-HHmmss-fff}.json"):null;
                    File.Replace(tmp,path,backup);
                }
                else File.Move(tmp,path,!first);
                _project=path;
                if(!same)SyncShelfArchive();
                _schema=file.Schema;
                _lastWrite=File.GetLastWriteTimeUtc(path);
                _savedState=snapshot;
                if(metadata==_metadataRevision)_metadataChange=false;
                if(!Dirty)ClearRecovery();
                _autoSaved=automatic;
                if(!automatic || first)SaveRecent(path);
                if(automatic)
                {
                    UpdateSaveLabel();
                    if(Dirty)QueueRecovery();
                }
                else UpdateEditor();
                return !Dirty;
            }
            finally{RemoveRecovery(tmp);}
        }
        finally{_writeGate.Release();}
    }

    private void SaveRecent(string path)
    {
        if (Program.EditorCheck != null) return;
        try
        {
            Directory.CreateDirectory(ProjectHome);
            File.WriteAllText(RecentPath, AppStorage.StorePath(path));
            RememberProject(path);
        }
        catch (Exception) { }
    }

    private static ProjectFile NewIdentities(ProjectFile input)
    {
        var ids=new Dictionary<Guid,Guid>();
        Guid Next(Guid old)
        {
            if(old==Guid.Empty) throw new InvalidDataException(Ui("工程包含空的素材编号。"));
            if(!ids.TryGetValue(old,out var next)) ids[old]=next=Guid.NewGuid();
            return next;
        }
        return input with
        {
            Assets=input.Assets.Select(a=>a with {Id=Next(a.Id)}).ToArray(),
            Clips=input.Clips.Select(c=>c with {Id=Next(c.Id),SourceId=Next(c.SourceId),StoryId=c.StoryId is {} shot?Next(shot):null}).ToArray(),
            Layers=input.Layers?.Select(r=>r with {Layer=r.Layer with {
                Id=Next(r.Layer.Id),SharedSource=r.Layer.SharedSource is { } id ? Next(id) : null }}).ToArray(),
            Library=input.Library?.Select(a=>a with {Id=Next(a.Id)}).ToArray(),
            Marks=input.Marks.Select(m=>m with {SourceId=Next(m.SourceId)}).ToArray(),
            Dialogue=input.Dialogue?.Select(c=>c with {Id=Next(c.Id)}).ToArray()
        };
    }

    private async Task LoadProject(string path,bool append=false)
    {
        var info = new FileInfo(path);
        var p = await Task.Run(()=>ReadManifest(path));
        if(p is {Schema:17,Assets.Length:0,Clips.Length:0,Marks.Length:0,Name.Length:>0 and <=85})
        {
            if(append)throw new InvalidDataException(Ui("空项目没有可追加的内容。"));
            OpenBlank(p,info);return;
        }
        p?.Setup?.Validate();
        if (p is not { Schema: 1 or 2 or 3 or 4 or 5 or 6 or 7 or 8 or 9 or 10 or 11 or 12 or 13 or 14 or 15 or 16 or 17 or 18, Assets.Length: > 0 and <= 512, Clips.Length: > 0 and <= 10000, Marks.Length: <= 20000, Name.Length: > 0 })
            throw new InvalidDataException(Ui("工程版本不兼容或内容无效。"));
        if(append)
        {
            if(_assets.Count+p.Assets.Length>512 || _marks.Count+p.Marks.Length>20000 ||
                _importedMedia.Count+(p.Library?.Length??0)>120) throw new InvalidDataException(Ui("合并后的素材或标记过多。"));
            p=NewIdentities(p);
        }
        var assets = new Dictionary<Guid, VideoAsset>();
        foreach (var file in p.Assets)
        {
            var origin = Path.GetFullPath(file.Path, info.DirectoryName!);
            if (origin.StartsWith(@"\\", StringComparison.Ordinal) ||
                !Formats.Contains(Path.GetExtension(origin), StringComparer.OrdinalIgnoreCase) || !File.Exists(origin))
                throw new InvalidDataException(Ui("请还原原始视频文件 ") + Path.GetFileName(origin));
            var source = await VideoAsset.Load(origin,file.Id,p.Schema>=17?file.TitleCanvas:null);
            if (file.WithCursor && source.Pointer?.HasPath != true) throw new InvalidDataException(Ui("请还原与 ") + Path.GetFileName(origin) + Ui(" 同名的 .cursor.json 文件，原工程未更改。"));
            if (Math.Abs(source.Duration - file.Length) > 3000) throw new InvalidDataException(Ui("原视频时长已改变。"));
            assets.Add(file.Id, source);
        }
        foreach (var item in p.Clips)
        {
            if (item.Pointer is not { Mode: not LensMode.Fixed } || !assets.TryGetValue(item.SourceId, out var src)) continue;
            if (src.Pointer == null || !src.Pointer.HasPath && (item.Pointer.Visible || item.Pointer.Mode == LensMode.Continuous))
                throw new InvalidDataException(Ui("工程引用的指针轨迹缺失。请还原视频旁边的 .cursor.json 或 .focus.json，原工程未更改。"));
        }
        var layers = p.Layers ?? [];
        if (layers.Length > 2048 || layers.Select(x => x.Layer.MediaId).Distinct().Count() > 120) throw new InvalidDataException(Ui("工程图层过多。"));
        var session = new EditSession(assets.ToDictionary(x => x.Key, x => x.Value.Duration), p.Clips, p.Canvas, layers.Select(x => x.Layer),
            new CaptionTrack(p.Dialogue ?? [], p.Typography, p.SubtitlesVisible), p.Sounds ?? default, p.Keys ?? default,
            p.Marks.Where(m=>m!=null && assets.ContainsKey(m.SourceId)));
        var extra = new Dictionary<Guid, StudioTrack>();
        foreach (var item in layers)
        {
            if (item.Layer.Card != null) continue;
            string local = Path.GetFullPath(item.Path, info.DirectoryName!);
            if(p.Schema<18&&item.Layer.KeepTime)throw new InvalidDataException(Ui("音轨时间设置与工程版本不一致。"));
            var allowed = item.Layer.Kind==LayerType.Audio ? Sounds.Concat(Formats) : item.Layer.AudioOnly ? Sounds : item.Layer.Kind == LayerType.Photo ? Photos : Formats;
            if (local.StartsWith(@"\\", StringComparison.Ordinal) || !allowed.Contains(Path.GetExtension(local), StringComparer.OrdinalIgnoreCase) || !File.Exists(local))
                throw new InvalidDataException(Ui("请还原叠加素材 ") + Path.GetFileName(local));
            if (extra.TryGetValue(item.Layer.MediaId, out var prior))
            {
                if (prior.Kind != item.Layer.Kind || !string.Equals(prior.Source, local, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException(Ui("工程图层引用不一致。"));
            }
            else extra.Add(item.Layer.MediaId, await StudioTrack.Load(local, item.Layer.Kind));
        }
        var bin = p.Library ?? [];
        if (bin.Length>120 || bin.Any(a=>a.Id==Guid.Empty) || bin.Select(a=>a.Id).Distinct().Count()!=bin.Length)
            throw new InvalidDataException(Ui("工程素材库无效。"));
        foreach (var item in bin)
        {
            string local=Path.GetFullPath(item.Path,info.DirectoryName!);
            var extensions=item.Kind switch { LayerType.Photo=>Photos, LayerType.Audio=>Sounds, LayerType.Video=>Formats, _=>[] };
            if (local.StartsWith(@"\\",StringComparison.Ordinal) || !extensions.Contains(Path.GetExtension(local),StringComparer.OrdinalIgnoreCase)
                || !File.Exists(local)) throw new InvalidDataException(Ui("请还原素材 ") + Path.GetFileName(local));
            if (extra.TryGetValue(item.Id,out var loaded))
            {
                if (loaded.Kind!=item.Kind || !StringComparer.OrdinalIgnoreCase.Equals(local,loaded.Source))
                    throw new InvalidDataException(Ui("素材库与时间线引用不一致。"));
            }
            else extra.Add(item.Id,await StudioTrack.Load(local,item.Kind));
        }
        if(append && _session!=null)
        {
            long boundary=Edit.Duration;
            if (Edit.Layers.Select(x=>x.MediaId).Distinct().Count()+layers.Select(x=>x.Layer.MediaId).Distinct().Count()>120)
                throw new InvalidDataException(Ui("两份工程的叠加素材合计超过 120 份。"));
            if(!_session.AppendProject(session, id => assets.TryGetValue(id, out var fresh) ? fresh.Keys : _assets.TryGetValue(id, out var original) ? original.Keys : null)) throw new InvalidOperationException(Ui("工程已变化，追加已取消。"));
            foreach(var item in bin) _importedMedia.Add(item.Id);
            foreach(var pair in extra) _tracks.Add(pair.Key,pair.Value);
            foreach(var pair in assets) { _assets.Add(pair.Key,pair.Value); ReadFocus(pair.Value); }
            _position=boundary; _rangeAnchor=null; _cueId=null;
            return;
        }
        _tracks.Clear(); _importedMedia.Clear();
        foreach(var item in bin) _importedMedia.Add(item.Id);
        foreach (var pair in extra) _tracks.Add(pair.Key, pair.Value);
        session.Select(p.Selected);
        ResetThumbnails();
        _assets.Clear();
        _clicks.Clear(); _paths.Clear();
        foreach (var entry in assets) { _assets.Add(entry.Key, entry.Value); ReadFocus(entry.Value); }
        _compareOriginal = false;
        if (_compareKey != null) { _compareKey.Background = ColorOf(Chrome); _compareKey.Content = Copy(Ui("对比"), 11, Sub, 600); }
        _compareBadge.Visibility = Visibility.Collapsed;
        ResetConversation();
        _session = session;
        _autoSaved=false;
        _savedState = session.Current;
        _metadataChange = false;
        _project = info.FullName;
        _schema = p.Schema;_projectSetup=p.Setup;
        _lastWrite = info.LastWriteTimeUtc;
        _position = Math.Clamp(p.Position, 0, session.Current.Duration);
        _name = p.Name;
        _shelf = Inspector.Library;
        _tab = session.Selection.Pointer != null ? Inspector.Pointer : Inspector.Canvas;
        _cueId = session.Current.Dialogue.At(_position)?.Id ?? session.Current.Dialogue.Cues.FirstOrDefault()?.Id;
        _folder = info.DirectoryName!;
        ResetScale();
        if (IsRecovery(info.FullName))
        {
            _restoreSource = info.FullName;
            _project = null; _savedState = null;
            _folder = Path.GetDirectoryName(assets.Values.First().Path)!;
            Notify(Ui("已恢复未保存的剪辑，请另存工程。"));
        }
        else SaveRecent(_project);
    }

    private async Task<bool> CanLeave()
    {
        if(!Dirty)return true;
        if(_dialog)return false;
        if(_autoSave && Program.Inspect==null)
        {
            _dialog=true;
            try{if(await AutoSaveNow())return true;}
            finally{_dialog=false;}
        }
        PausePlayback();
        _dialog = true;
        ContentDialogResult response;
        try
        {
            response = await new ContentDialog
            {
                XamlRoot = _root.XamlRoot,
                Title = Ui("保存剪辑更改？"),
                Content = Ui("工程只记录剪辑步骤和视频位置，不会改动原片。"),
                PrimaryButtonText = Ui("保存"),
                SecondaryButtonText = Ui("不保存"),
                CloseButtonText = Ui("取消"),
                DefaultButton = ContentDialogButton.Primary
            }.ShowAsync();
        }
        finally { _dialog = false; }
        return response == ContentDialogResult.Secondary || (response == ContentDialogResult.Primary && await SaveProject());
    }

    private async Task RenameProject()
    {
        if (_dialog || !Ready) return;
        _dialog = true;
        try
        {
            var input = new TextBox { Text = _name, MaxLength = 90, MinWidth = 290 };
            var dialog = new ContentDialog
            {
                XamlRoot = _root.XamlRoot,
                Title = Ui("项目名称"),
                Content = input,
                PrimaryButtonText = Ui("确定"),
                CloseButtonText = Ui("取消"),
                DefaultButton = ContentDialogButton.Primary
            };
            if (await ShowSheet(dialog) == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(input.Text))
            {
                _name = input.Text.Trim(); _metadataChange = true; UpdateEditor();
            }
        }
        finally { _dialog = false; }
    }

    private async Task ExportDialog(bool selection = false)
    {
        if (!Ready || _dialog || _exportCancel != null) return;
        PausePlayback();
        _dialog = true;
        try
        {
            var panel = Rail(InterfaceStyle.Gap, true);
            panel.Width = 356;
            var original = _session!;
            var choices = Enumerable.Range(1, Edit.Clips.Count).Select(i => Ui("第 ") + i + Ui(" 段")).ToArray();
            var title = new TextBox { FontFamily = StudioFont, FontSize = InterfaceStyle.Heading, Header = Ui("文件名"), Text = SafeName(_name) + " - 剪辑", MaxLength = 100 };
            panel.Children.Add(title);
            var codec = SelectBox(Ui("格式"), ["MP4  ·  H.264", "MP4  ·  HEVC", Ui("M4A  ·  仅音频")], _exportKind);
            panel.Children.Add(codec);
            var ranges = Matrix([-1, 12, -1]);
            var (rFrom, rTo) = SelectedRange();
            var from = Put(ranges, SelectBox(Ui("起始片段"), choices, selection ? rFrom : 0));
            var to = Put(ranges, SelectBox(Ui("结束片段"), choices, selection ? rTo : Edit.Clips.Count - 1), 2);
            var work=WorkRange;
            CheckBox? exact=null;
            if(work is {} span)
            {
                exact=new CheckBox {Content=UiF($"导出所标区间   {Stamp(span.Start,true)}  —  {Stamp(span.End,true)}"),IsChecked=selection};
                panel.Children.Add(exact);
                ranges.Visibility=selection?Visibility.Collapsed:Visibility.Visible;
            }
            panel.Children.Add(ranges);
            EditSnapshot Range() => exact?.IsChecked==true && work is {} marked ? original.Range(marked)
                : original.Range(Math.Min(from.SelectedIndex, to.SelectedIndex), Math.Max(from.SelectedIndex, to.SelectedIndex));
            var row = Matrix([-1, 12, -1]);
            var resolution = Put(row, SelectBox(Ui("分辨率上限"), ["720p", "1080p", "1440p", "4K"], _exportSize));
            var fps = Put(row, SelectBox(Ui("帧率"), ["30 fps", "60 fps"], OutputRate==60?1:0), 2);
            panel.Children.Add(row);
            int[] limits = [720, 1080, 1440, 2160];
            var spec = Copy("", 12, Sub);
            void Describe()
            {
                if (resolution.SelectedIndex < 0) return;
                if (from.SelectedIndex < 0 || to.SelectedIndex < 0) return;
                var range = Range();
                var size = EditorMedia.Size(range, _assets, limits[resolution.SelectedIndex]);
                row.Visibility = codec.SelectedIndex == 2 ? Visibility.Collapsed : Visibility.Visible;
                bool partial=exact?.IsChecked==true||from.SelectedIndex!=0||to.SelectedIndex!=Edit.Clips.Count-1;
                var scope=partial?Ui("仅导出选段"):Ui("导出全片");
                spec.Text = $"{scope}   {Stamp(range.Duration,true)}  ·  " + (codec.SelectedIndex==2?Ui("AAC 音频"):$"{size.Width} × {size.Height}  ·  {codec.SelectedItem}");
            }
            if(exact!=null)exact.Click+=(_,_)=>{ranges.Visibility=exact.IsChecked==true?Visibility.Collapsed:Visibility.Visible;Describe();};
            Describe();
            resolution.SelectionChanged += (_, _) => Describe();
            codec.SelectionChanged += (_, _) => Describe();
            from.SelectionChanged += (_, _) => { if (from.SelectedIndex > to.SelectedIndex) to.SelectedIndex = from.SelectedIndex; Describe(); };
            to.SelectionChanged += (_, _) => { if (to.SelectedIndex < from.SelectedIndex) from.SelectedIndex = to.SelectedIndex; Describe(); };
            spec.TextWrapping=TextWrapping.Wrap;
            panel.Children.Add(spec);
            var acceleration=new CheckBox{Content=Ui("自动加速 · 原画直出与高性能显卡优先"),IsChecked=true};
            panel.Children.Add(acceleration);
            var vendor=new CheckBox{Content=Ui("单片快剪失败时允许调用本机 FFmpeg"),IsChecked=false};
            panel.Children.Add(vendor);
            var hint=Copy(Ui("内置 GPU 合成支持画中画和字幕，无需另装工具。原画直出保留源文件元数据。关闭自动加速可重新编码。"),11.5,Sub);
            hint.TextWrapping=TextWrapping.Wrap;panel.Children.Add(hint);
            void SetAccelerationVisibility()
            {
                acceleration.Visibility=hint.Visibility=codec.SelectedIndex==2?Visibility.Collapsed:Visibility.Visible;
                vendor.Visibility=ClipRenderer.VendorToolsAvailable && codec.SelectedIndex!=2 && acceleration.IsChecked==true?
                    Visibility.Visible:Visibility.Collapsed;
            }
            acceleration.Click+=(_,_)=>SetAccelerationVisibility();
            codec.SelectionChanged+=(_,_)=>SetAccelerationVisibility();
            SetAccelerationVisibility();
            var folder = Copy(_folder, 12, Sub);
            folder.IsHitTestVisible = true;
            folder.TextWrapping = TextWrapping.Wrap;
            folder.MaxLines = 2;
            ToolTipService.SetToolTip(folder, _folder);
            panel.Children.Add(Word(Ui("更改保存目录"), Ui("选择导出文件夹"), async () =>
            {
                try
                {
                    var picker = new DirectoryPicker();
                    picker.FileTypeFilter.Add("*");
                    WinRT.Interop.InitializeWithWindow.Initialize(picker, _hwnd);
                    var selected = await picker.PickSingleFolderAsync();
                    if (selected != null)
                    {
                        folder.Text = _folder = selected.Path;
                        ToolTipService.SetToolTip(folder, _folder);
                    }
                }
                catch (Exception ex) { folder.Text = ex.Message; }
            }, 0, "\uE8B7", false, 32, Well));
            panel.Children.Add(folder);
            var dialog = new ContentDialog
            {
                XamlRoot = _root.XamlRoot,
                Title = Ui("导出视频"),
                Content = SheetBody(panel),
                PrimaryButtonText = Ui("开始导出"),
                CloseButtonText = Ui("取消"),
                DefaultButton = ContentDialogButton.Primary
            };
            if (await ShowSheet(dialog) != ContentDialogResult.Primary) return;
            _exportKind=codec.SelectedIndex;
            if(_exportKind!=2)
            {
                _exportSize=resolution.SelectedIndex;
                if(OutputRate!=(fps.SelectedIndex==1?60:30))_exportRate=fps.SelectedIndex+1;
            }
            SavePreferences();
            StopRender();
            if (_autoSave && Dirty) await AutoSaveNow();
            var progress = new ProgressBar { Minimum = 0, Maximum = 100, Width = 320, Foreground = ColorOf(AccentBlue) };
            var report = Copy(Ui("正在准备视频…"), 13, Sub);
            report.TextWrapping = TextWrapping.Wrap; report.MaxWidth=320;
            var content = Rail(16, true);
            content.Children.Add(report); content.Children.Add(progress);
            var running = new ContentDialog { XamlRoot = _root.XamlRoot, Title = Ui("正在导出"), Content = content, CloseButtonText = Ui("取消导出") };
            using var exportSignal=AppUpdates.BeginExport();
            using var cancel = _exportCancel = new CancellationTokenSource();
            // Avoid a second 4K seek graph and background indexing behind a modal.
            ParkPreview(true);
            bool done = false;
            running.Closing += (_, args) =>
            {
                if (!done) { args.Cancel = true; cancel.Cancel(); report.Text = Ui("正在取消…"); }
            };
            var visible = running.ShowAsync();
            string output;
            var range = Range();
            var timer = Stopwatch.StartNew();
            async Task HoldForRecorder()
            {
                timer.Stop();
                bool now = false;
                var skip = Word(Ui("立即并行导出"), Ui("录制和导出同时使用显卡时可能卡顿"), () => now = true, 126);
                content.Children.Add(skip);
                progress.IsIndeterminate = true;
                try
                {
                    while (!now && EditorMedia.RecordingActive)
                    {
                        report.Text = Ui("录制中，结束后自动导出。可选择立即并行。");
                        await Task.Delay(450, cancel.Token);
                    }
                }
                finally
                {
                    progress.IsIndeterminate = false;
                    content.Children.Remove(skip);
                    timer.Start();
                }
            }
            var stage=new ExportStage(message=>
            {
                if(done || cancel.IsCancellationRequested)return;
                report.Text = message;
            });
            try
            {
                var monitor = new Progress<double>(percent =>
                {
                    if (!done && !cancel.IsCancellationRequested) { progress.Value = Math.Clamp(percent, 0, 100); report.Text = $"{stage.Name}   {percent:F0}%"; }
                });
                output = await EditorMedia.Export(range, _assets, limits[resolution.SelectedIndex], fps.SelectedIndex == 0 ? 30 : 60,
                    _folder, title.Text, monitor, cancel.Token, _tracks, (ExportCodec)codec.SelectedIndex,acceleration.IsChecked==true,stage,vendor.IsChecked==true,HoldForRecorder,_useSegments?CacheSettings:null);
                timer.Stop();
            }
            finally
            {
                done = true;
                _exportCancel = null;
                running.Hide();
                await visible;
            }
            double elapsed = Math.Max(.001, timer.Elapsed.TotalSeconds);
            double duration = EditSession.Time(range.Duration).TotalSeconds;
            var summary = UiF($"{stage.Name}  ·  {elapsed:0.00} 秒  ·  {duration / elapsed:0.##}× 实时");
            var info = Rail(8, true);
            var name = Copy(Path.GetFileName(output), 14, Text);
            name.TextWrapping = TextWrapping.Wrap;
            info.Children.Add(name);
            var timing = Copy(summary, 12, Sub);
            timing.TextWrapping = TextWrapping.Wrap;
            info.Children.Add(timing);
            // Keep the clipboard report useful for a different machine without
            // including a title, personal path, subtitles or a media sample.
            var tools = !ClipRenderer.VendorToolsAvailable ? Ui("未检出") : vendor.IsChecked == true ? Ui("允许") : Ui("关闭");
            string diagnostic = $"BaiCut · {spec.Text} · {fps.SelectedItem}\n{summary}\n" +
                UiF($"主轨 {range.Clips.Count} 段 · 叠加 {range.Layers.Count} 段 · 字幕 {range.Dialogue.Cues.Count} 条\n") +
                UiF($"自动加速 {(acceleration.IsChecked == true ? Ui("开") : Ui("关"))} · FFmpeg 显卡编码 {tools}");
            Button copy = null!;
            copy = Word(Ui("复制性能信息"), Ui("只复制导出参数和计时，不含文件名或路径"), () =>
            {
                try
                {
                    var data = new DataPackage();
                    data.SetText(diagnostic);
                    Clipboard.SetContent(data);
                    copy.Content = Copy(Ui("已复制"), 12, Text);
                }
                catch (Exception) { copy.Content = Copy(Ui("剪贴板忙，请重试"), 12, Text); }
            }, 146, height: 32, fill: Well);
            var metrics=new Dictionary<string,string>{
                ["stage"]="export",["durationMs"]=((long)(duration*1000)).ToString(),
                ["elapsedMs"]=((long)timer.Elapsed.TotalMilliseconds).ToString(),
                ["segments"]=range.Clips.Count.ToString(),["overlays"]=range.Layers.Count.ToString(),
                ["subtitles"]=range.Dialogue.Cues.Count.ToString(),
                ["acceleration"]=acceleration.IsChecked==true?"on":"off"
            };
            string? gpu=null;
            if(codec.SelectedIndex!=2)
            {
                var dimensions=EditorMedia.Size(range,_assets,limits[resolution.SelectedIndex]);
                metrics["width"]=dimensions.Width.ToString();metrics["height"]=dimensions.Height.ToString();
                metrics["codec"]=codec.SelectedIndex==1?"HEVC":"H264";
                metrics["fps"]=fps.SelectedIndex==0?"30":"60";
                metrics["mode"]=stage.Name.Contains("原画快剪")?"passthrough":
                    stage.Name.Contains("硬件编码")?"hardware":stage.Name.Contains("兼容编码")?"software":"unknown";
                const string d3d="D3D11 合成 · ";
                if(stage.Name.StartsWith(d3d,StringComparison.Ordinal))gpu=stage.Name[d3d.Length..].Split('\n')[0];
            }
            _exportContext=new("export",metrics,gpu);
            bool feedback=false;
            ContentDialog? completed=null;
            var buttons=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8};
            if(codec.SelectedIndex!=2)buttons.Children.Add(copy);
            buttons.Children.Add(Word(Ui("反馈此问题"),Ui("反馈本次导出"),()=>{feedback=true;completed?.Hide();},122,height:32,fill:Well));
            info.Children.Add(buttons);
            completed = new ContentDialog
            {
                XamlRoot = _root.XamlRoot,
                Title = Ui("导出完成"),
                Content = info,
                PrimaryButtonText = Ui("播放视频"),
                SecondaryButtonText = Ui("在文件夹中显示"),
                CloseButtonText = Ui("完成")
            };
            var result=await completed.ShowAsync();
            if(feedback){_dialog=false;OpenFeedback();return;}
            if (result == ContentDialogResult.Primary) Process.Start(new ProcessStartInfo(output) { UseShellExecute = true });
            else if (result == ContentDialogResult.Secondary) Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { "/select,", output } });
        }
        catch (OperationCanceledException) { Notify(Ui("已取消导出。")); }
        catch (Exception ex)
        {
            _exportContext=FeedbackContext.Error("export","export",ex.HResult);
            Notify(Ui("导出失败。")+ex.Message+Ui(" 可在剪辑设置中反馈。"));
            if(!_closed&&Program.Inspect==null)
            {
                try{
                    var failed=new ContentDialog{XamlRoot=_root.XamlRoot,Title=Ui("导出失败"),
                        Content=Ui("原片和工程保留。可以查看错误代码、反馈此问题，或稍后重试。"),
                        PrimaryButtonText=Ui("反馈此问题"),CloseButtonText=Ui("关闭")};
                    if(await failed.ShowAsync()==ContentDialogResult.Primary){_dialog=false;OpenFeedback();}
                }catch(Exception){ /* The owner may already have closed. */ }
            }
        }
        finally
        {
            _dialog = false;
            _exportCancel = null;
            if (!_closed) ParkPreview(_catalogWindow!=null ||
                AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter
                    { State: Microsoft.UI.Windowing.OverlappedPresenterState.Minimized });
        }
    }
}

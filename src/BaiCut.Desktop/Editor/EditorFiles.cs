using System.Diagnostics;
using System.Text.Json;
using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage;
using Windows.Storage.Pickers;
using EditorPicker = Windows.Storage.Pickers.FileOpenPicker;
using DirectoryPicker = Windows.Storage.Pickers.FolderPicker;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private sealed record FileRef(Guid Id, string Path, long Length);
    private sealed record ProjectFile(int Schema, string Name, FileRef[] Assets, EditClip[] Clips, CanvasLook Canvas,
        EditorMark[] Marks, long Position, int Selected);
    private CancellationTokenSource? _exportCancel;
    private bool _metadataChange;
    private static string[] Formats => [".mp4", ".mov", ".m4v", ".wmv", ".mkv", ".avi", ".webm"];
    private static string ProjectHome => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BaiCut");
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
            foreach (var ext in Formats) picker.FileTypeFilter.Add(ext);
            if (!append) picker.FileTypeFilter.Add(".json");
            files = await picker.PickMultipleFilesAsync();
        }
        catch (Exception ex) { Notify(ex.Message); }
        finally { _dialog = false; }
        if (files?.Count > 0) await ImportMany(files.Select(f => f.Path).ToArray(), append);
    }

    private async Task ImportMany(string[] files, bool append = true)
    {
        if (_loading || _closed || _dialog || files.Length == 0) return;
        bool project = files.Length == 1 && files[0].EndsWith(".json", StringComparison.OrdinalIgnoreCase);
        if (!project && files.Any(file => !Formats.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase)))
        {
            Notify("请选择 MP4 等视频文件，或单独打开一个 BaiCut 工程。"); return;
        }
        if ((project || !append) && !await CanLeave()) return;
        PausePlayback();
        _loading = true;
        UpdateEditor();
        try
        {
            if (project) await LoadProject(files[0]);
            else
            {
                var incoming = new List<VideoAsset>();
                foreach (var path in files)
                {
                    var existing = _assets.Values.Concat(incoming).FirstOrDefault(a => string.Equals(a.Path, path, StringComparison.OrdinalIgnoreCase));
                    incoming.Add(existing ?? await VideoAsset.Load(path));
                    if (_closed) return;
                }
                if (!append || _session == null)
                {
                    ResetThumbnails(); _assets.Clear(); _marks.Clear(); _project = null; _session = null; _position = 0;
                    _name = Path.GetFileNameWithoutExtension(incoming[0].Path);
                    _folder = Path.GetDirectoryName(incoming[0].Path)!;
                    _metadataChange = false;
                    _zoom.Value = 1;
                    _tab = Inspector.Canvas;
                }
                foreach (var source in incoming)
                {
                    if (_assets.TryAdd(source.Id, source)) ReadMarkers(source);
                    if (_session == null)
                    {
                        _session = new EditSession(source.Id, source.Duration);
                        _savedState = _session.Current;
                    }
                    else
                    {
                        _position = _session.Current.Duration;
                        _session.Append(source.Id, source.Duration);
                    }
                }
            }
            if (_closed) return;
            _loading = false;
            UpdateEditor();
            FollowCursor();
            await RebuildPreview();
            foreach (var asset in _assets.Values) StartThumbnails(asset);
        }
        catch (Exception ex)
        {
            Program.Trace(ex.ToString());
            Notify("打开失败。" + ex.Message);
        }
        finally
        {
            if (_loading && !_closed) { _loading = false; UpdateEditor(); }
        }
    }

    private void ReadMarkers(VideoAsset asset)
    {
        string file = Path.ChangeExtension(asset.Path, ".markers.txt");
        try
        {
            if (!File.Exists(file) || new FileInfo(file).Length > 1024 * 1024) return;
            foreach (string line in File.ReadLines(file).Take(2000))
            {
                if (TimeSpan.TryParse(line.Split(' ')[0], out var t))
                {
                    long stamp = EditSession.Ticks(t);
                    if (stamp >= 0 && stamp < asset.Duration) _marks.Add(new(asset.Id, stamp));
                }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static string SafeName(string name)
    {
        string clean = string.Concat(name.Split(Path.GetInvalidFileNameChars())).Trim().TrimEnd('.');
        return clean.Length == 0 ? "BaiCut" : clean[..Math.Min(85, clean.Length)];
    }

    private async Task<bool> SaveProject()
    {
        if (!Ready || _dialog) return false;
        try
        {
            var path = _project;
            if (path == null)
            {
                _dialog = true;
                var picker = new FileSavePicker { SuggestedFileName = SafeName(_name) + ".baicut", SuggestedStartLocation = PickerLocationId.VideosLibrary };
                WinRT.Interop.InitializeWithWindow.Initialize(picker, _hwnd);
                picker.FileTypeChoices.Add("BaiCut 剪辑工程", new List<string> { ".json" });
                var file = await picker.PickSaveFileAsync();
                if (file == null) return false;
                path = file.Path;
                if (!path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("请选择 JSON 工程文件。");
            }
            _dialog = false;
            await Persist(path);
            Notify("工程已保存，原视频请留在原位。");
            return true;
        }
        catch (Exception ex) { Notify("无法保存工程。" + ex.Message); return false; }
        finally { _dialog = false; }
    }

    private async Task Persist(string path)
    {
        if (_session == null) return;
        string folder = Path.GetDirectoryName(path)!;
        string tmp = Path.Combine(folder, $".{Guid.NewGuid():N}.tmp");
        var snapshot = Edit;
        var assets = _assets.Values.Select(a => new FileRef(a.Id, Path.GetRelativePath(folder, a.Path), a.Duration)).ToArray();
        var file = new ProjectFile(snapshot.Clips.Any(c => c.Caption != null) ? 2 : 1, _name, assets, snapshot.Clips.ToArray(), snapshot.Look, _marks.ToArray(), _position, _session.Selected);
        try
        {
            await File.WriteAllTextAsync(tmp, JsonSerializer.Serialize(file, JsonSerializerOptions.Web));
            File.Move(tmp, path, true);
            _project = path;
            _savedState = snapshot;
            _metadataChange = false;
            SaveRecent(path);
            UpdateEditor();
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }

    private static void SaveRecent(string path)
    {
        if (Program.EditorCheck != null) return;
        try
        {
            Directory.CreateDirectory(ProjectHome);
            File.WriteAllText(RecentPath, path);
        }
        catch (Exception) { }
    }

    private async Task LoadProject(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length > 8 * 1024 * 1024) throw new InvalidDataException("无法读取此工程。");
        var p = JsonSerializer.Deserialize<ProjectFile>(await File.ReadAllTextAsync(path), JsonSerializerOptions.Web);
        if (p is not { Schema: 1 or 2, Assets.Length: > 0 and <= 512, Clips.Length: > 0 and <= 10000, Marks.Length: <= 20000, Name.Length: > 0 })
            throw new InvalidDataException("工程版本不兼容或内容无效。");
        var assets = new Dictionary<Guid, VideoAsset>();
        foreach (var file in p.Assets)
        {
            var origin = Path.GetFullPath(file.Path, info.DirectoryName!);
            if (origin.StartsWith(@"\\", StringComparison.Ordinal) ||
                !Formats.Contains(Path.GetExtension(origin), StringComparer.OrdinalIgnoreCase) || !File.Exists(origin))
                throw new InvalidDataException("请还原原始视频文件 " + Path.GetFileName(origin));
            var source = await VideoAsset.Load(origin, file.Id);
            if (Math.Abs(source.Duration - file.Length) > 3000) throw new InvalidDataException("原视频时长已改变。");
            assets.Add(file.Id, source);
        }
        var session = new EditSession(assets.ToDictionary(x => x.Key, x => x.Value.Duration), p.Clips, p.Canvas);
        session.Select(p.Selected);
        ResetThumbnails();
        _assets.Clear();
        foreach (var entry in assets) _assets.Add(entry.Key, entry.Value);
        _marks.Clear();
        _marks.AddRange(p.Marks.Where(m => assets.ContainsKey(m.SourceId)));
        _session = session;
        _savedState = session.Current;
        _metadataChange = false;
        _project = info.FullName;
        _position = Math.Clamp(p.Position, 0, session.Current.Duration);
        _name = p.Name;
        _folder = info.DirectoryName!;
        _zoom.Value = 1;
        SaveRecent(_project);
    }

    private async Task<bool> CanLeave()
    {
        if (!Dirty) return true;
        if (_dialog) return false;
        PausePlayback();
        _dialog = true;
        ContentDialogResult response;
        try
        {
            response = await new ContentDialog
            {
                XamlRoot = _root.XamlRoot,
                Title = "保存剪辑更改？",
                Content = "工程只记录剪辑步骤和视频位置，不会改动原片。",
                PrimaryButtonText = "保存",
                SecondaryButtonText = "不保存",
                CloseButtonText = "取消",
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
                Title = "项目名称",
                Content = input,
                PrimaryButtonText = "确定",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Primary
            };
            if (await dialog.ShowAsync() == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(input.Text))
            {
                _name = input.Text.Trim(); _metadataChange = true; UpdateEditor();
            }
        }
        finally { _dialog = false; }
    }

    private async Task ExportDialog()
    {
        if (!Ready || _dialog || _exportCancel != null) return;
        PausePlayback();
        _dialog = true;
        try
        {
            var panel = Rail(12, true);
            panel.Width = 345;
            var title = new TextBox { Header = "文件名", Text = SafeName(_name) + " - 剪辑", MaxLength = 100 };
            panel.Children.Add(title);
            var row = Matrix([-1, 12, -1]);
            var resolution = Put(row, new ComboBox { Header = "分辨率上限", ItemsSource = new[] { "720p", "1080p", "1440p", "4K" }, SelectedIndex = 1, HorizontalAlignment = HorizontalAlignment.Stretch });
            var fps = Put(row, new ComboBox { Header = "帧率", ItemsSource = new[] { "30 fps", "60 fps" }, SelectedIndex = _assets.Values.First().Fps > 40 ? 1 : 0, HorizontalAlignment = HorizontalAlignment.Stretch }, 2);
            panel.Children.Add(row);
            int[] limits = [720, 1080, 1440, 2160];
            var spec = Copy("", 12, Sub);
            void Describe()
            {
                if (resolution.SelectedIndex < 0) return;
                var size = EditorMedia.Size(Edit, _assets, limits[resolution.SelectedIndex]);
                spec.Text = $"{size.Width} × {size.Height}    ·    {Stamp(Edit.Duration, true)}    ·    MP4 / H.264";
            }
            Describe();
            resolution.SelectionChanged += (_, _) => Describe();
            panel.Children.Add(spec);
            var folder = Copy(_folder, 12, Sub);
            folder.MaxWidth = 335;
            panel.Children.Add(Word("更改保存目录", "选择导出文件夹", async () =>
            {
                try
                {
                    var picker = new DirectoryPicker();
                    picker.FileTypeFilter.Add("*");
                    WinRT.Interop.InitializeWithWindow.Initialize(picker, _hwnd);
                    var selected = await picker.PickSingleFolderAsync();
                    if (selected != null) folder.Text = _folder = selected.Path;
                }
                catch (Exception ex) { folder.Text = ex.Message; }
            }, 150, "\uE8B7", false, 34, Paper));
            panel.Children.Add(folder);
            var dialog = new ContentDialog
            {
                XamlRoot = _root.XamlRoot,
                Title = "导出视频",
                Content = panel,
                PrimaryButtonText = "开始导出",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Primary
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            var progress = new ProgressBar { Minimum = 0, Maximum = 100, Width = 320, Foreground = ColorOf(AccentBlue) };
            var report = Copy("正在准备视频…", 13, Sub);
            var content = Rail(16, true);
            content.Children.Add(report); content.Children.Add(progress);
            var running = new ContentDialog { XamlRoot = _root.XamlRoot, Title = "正在导出", Content = content, CloseButtonText = "取消导出" };
            using var cancel = _exportCancel = new CancellationTokenSource();
            bool done = false;
            running.Closing += (_, args) =>
            {
                if (!done) { args.Cancel = true; cancel.Cancel(); report.Text = "正在取消…"; }
            };
            var visible = running.ShowAsync();
            string output;
            try
            {
                var monitor = new Progress<double>(percent =>
                {
                    if (!done && !cancel.IsCancellationRequested) { progress.Value = Math.Clamp(percent, 0, 100); report.Text = $"正在编码   {percent:F0}%"; }
                });
                output = await EditorMedia.Export(Edit, _assets, limits[resolution.SelectedIndex], fps.SelectedIndex == 0 ? 30 : 60,
                    _folder, title.Text, monitor, cancel.Token);
            }
            finally
            {
                done = true;
                _exportCancel = null;
                running.Hide();
                await visible;
            }
            var result = await new ContentDialog
            {
                XamlRoot = _root.XamlRoot,
                Title = "导出完成",
                Content = Path.GetFileName(output),
                PrimaryButtonText = "播放视频",
                SecondaryButtonText = "在文件夹中显示",
                CloseButtonText = "完成"
            }.ShowAsync();
            if (result == ContentDialogResult.Primary) Process.Start(new ProcessStartInfo(output) { UseShellExecute = true });
            else if (result == ContentDialogResult.Secondary) Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { "/select,", output } });
        }
        catch (OperationCanceledException) { Notify("已取消导出。"); }
        catch (Exception ex) { Notify("导出失败。" + ex.Message); }
        finally { _dialog = false; _exportCancel = null; }
    }
}

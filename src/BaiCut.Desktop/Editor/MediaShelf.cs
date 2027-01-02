using BaiCut.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private readonly StackPanel _imports = Rail(5);
    private bool _showShelfSearch, _browseCards, _listAssets;
    private int _filterAssets, _assetLimit = 36, _cardWidth = 77;
    private string _shelfText = "";

    private void OpenMediaFolder()
    {
        try
        {
            if (!Directory.Exists(_folder)) { Notify(Ui("导入视频后可在这里打开素材目录。")); return; }
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_folder) { UseShellExecute = true });
        }
        catch (Exception ex) { Notify(ex.Message); }
    }

    private void BuildShelfHeader(Grid head)
    {
        var section = Matrix([-1, 0]); Put(head, section);
        Put(section, _binTitle);
        Put(section, _imports, 1).Margin = new Thickness(1, 0, 6, 0);
        _imports.Children.Add(Glyph("\uE721", Ui("查找素材    Ctrl+F"), () =>
        {
            _showShelfSearch = !_showShelfSearch; if (!_showShelfSearch) _shelfText = "";
            RefreshShelf();
        }, 13, 20, Sub));
        Button select = null!;
        select = Labeled("plus", Ui("导入"), Ui("导入素材"), () => Menu(select, ImportOptions()), 62, 24, Blue, Tint, 13, 11.5);
        _imports.Children.Add(select);
    }

    private IEnumerable<(string, Action)> ImportOptions()
    {
        yield return (Ui("新建独立项目并复制视频…"),()=>_=NewCatalogProject());
        yield return (Ui("添加视频或图片到主轨"), () => _ = ChooseFiles(true));
        yield return (Ui("从手机复制视频…"), () => _ = NewCatalogProject(true,Ready));
        yield return (Ui("打开剪辑工程"), () => _ = ChooseFiles(false));
        yield return (Ui("摄像头口播 / 采集设备"), () => _ = RecordCamera());
        if (!Ready) yield break;
        yield return (Ui("手机视频作为画中画…"),()=>_=NewCatalogProject(true,inset:true));
        yield return (Ui("图片或画中画"), () => _ = ImportTrack(false));
        yield return (Ui("添加音频"), () => _ = ImportTrack(true));
        yield return (Ui("动态标题模板 .dogsctitle"), () => _ = ImportDesigns());
        yield return (Ui("HTML 动效"), () => _ = ImportMotion());
        yield return (Ui("字幕 SRT"), () => _ = ImportSrt());
    }
    private sealed record ShelfItem(string Name, string Type, ImageSource? Thumbnail, string Duration, Action Select, Action Add, string? AudioPath = null, BaiCut.Media.Windows.VideoAsset? VideoAsset = null);

    private List<ShelfItem> ProjectItems()
    {
        var result = new List<ShelfItem>();
        if (_browseCards)
        {
            foreach (var card in Templates)
                result.Add(new(card.Title, Ui("动效"), CardPreview(card), "", () => AddCard(card), () => AddCard(card)));
            return result;
        }
        if (!Ready) return result;
        foreach (var asset in _assets.Values)
        {
            void Append()
            {
                if (!Ready || !_assets.ContainsKey(asset.Id) || _clipLocked) return;
                long end = Edit.Duration; _session!.Append(asset.Id, asset.Duration, asset.Pointer?.Default); Changed(end);
            }
            void Jump()
            {
                if (!Ready) return;
                int first = Edit.Clips.ToList().FindIndex(c => c.SourceId == asset.Id);
                if (first < 0) { Append(); return; }
                PausePlayback(); _session!.Select(first); Seek(Edit.At(first)); FollowCursor(true); DrawInspector(); DrawTimeline();
            }
            bool recorded = _clicks.ContainsKey(asset.Id) || _paths.Contains(asset.Id) || Path.GetFileName(asset.Path).StartsWith("BaiCut-", StringComparison.OrdinalIgnoreCase);
            result.Add(new(Path.GetFileNameWithoutExtension(asset.Path), recorded ? Ui("录制") : Ui("视频"),
                _thumbs.TryGetValue(asset.Id, out var thumbs) ? thumbs[0] : null, Stamp(asset.Duration), Jump, Append, VideoAsset: asset));
        }
        foreach (var layer in Edit.Layers.DistinctBy(x => x.MediaId))
        {
            if (layer.Card is { } card)
            {
                result.Add(new(card.Title, Ui("动效"), card.Art==null?CardPreview(card):null, "", () => GoToCard(layer), () => AddCard(card))); continue;
            }
            var track = _tracks[layer.MediaId];
            string kind = layer.AudioOnly ? Ui("音频") : layer.Kind == LayerType.Photo ? Ui("图片") : Ui("视频");
            ImageSource? photo = null;
            if (kind == Ui("视频") && !layer.AudioOnly)
            {
                var original = _assets.Values.FirstOrDefault(a => StringComparer.OrdinalIgnoreCase.Equals(a.Path, track.Source));
                if (original != null && _thumbs.TryGetValue(original.Id, out var strip)) photo = strip[0];
            }
            if (layer.Kind == LayerType.Photo) photo = new BitmapImage(new Uri(track.Source)) { DecodePixelWidth = 200 };
            result.Add(new(Path.GetFileNameWithoutExtension(track.Source), kind, photo, Stamp(layer.Length), () =>
            {
                _chosenLayer = layer.Id; PausePlayback(); Seek(layer.Start); SwitchTab(Inspector.Layers);
            }, () =>
            {
                if (!Ready || Edit.Layers.Count >= 2048) return;
                long start = Math.Min(Edit.Duration - 1, _position);
                var next = layer with { Id = Guid.NewGuid(), SharedSource = layer.MediaId, Start = start, Length = Math.Min(layer.Length, Edit.Duration - start) };
                if (!_session!.SetLayer(next)) return;
                _chosenLayer = next.Id; _tab = Inspector.Layers; Changed(start);
            }, AudioPath: layer.AudioOnly ? track.Source : null));
        }
        var placed=Edit.Layers.Select(l=>l.MediaId).ToHashSet();
        foreach (var id in _importedMedia)
        {
            if(placed.Contains(id) || !_tracks.TryGetValue(id,out var asset)) continue;
            string label=asset.Kind switch { LayerType.Photo=>Ui("图片"), LayerType.Video=>Ui("视频"), _=>Ui("音频") };
            ImageSource? image=asset.Kind==LayerType.Photo ? new BitmapImage(new Uri(asset.Source)){DecodePixelWidth=200} : null;
            void Place()
            {
                if (!Ready || !_tracks.ContainsKey(id) || Edit.Layers.Count>=2048) return;
                long start=Math.Min(_position,Edit.Duration-1);
                long length=Math.Min(Edit.Duration-start,asset.Kind==LayerType.Photo ? 270000 : asset.Duration);
                var layer=new LayerClip(Guid.NewGuid(),asset.Kind,start,length){SharedSource=id};
                if(!_session!.SetLayer(layer)) return;
                _chosenLayer=layer.Id; _tab=Inspector.Layers; Changed(start);
            }
            result.Add(new(Path.GetFileNameWithoutExtension(asset.Source),label,image,
                asset.Kind==LayerType.Photo ? "" : Stamp(asset.Duration),Place,Place,asset.Kind==LayerType.Audio ? asset.Source : null));
        }
        return result;
    }

    private void MediaShelf()
    {
        var body = Matrix(rows: [0, 0, 0, -1, 0]); _binBody.Children.Add(body);
        var tabs = Put(body, Matrix([-1, -1, 23]));
        tabs.Margin = new Thickness(10, 10, 10, 6);
        var data = _browseCards?[]:ProjectItems();
        var segment = Put(tabs, Matrix([-1, -1])); Grid.SetColumnSpan(segment, 2);
        segment.Padding = new Thickness(2); segment.Background = ColorOf(Well); segment.CornerRadius = new CornerRadius(8);
        for (int i = 0; i < 2; i++)
        {
            bool active = _browseCards == (i == 1), browse = i == 1;
            string label = browse ? Ui("素材库") : Ui("本项目 ") + (_assets.Count + (_session?.Current.Layers.DistinctBy(x => x.MediaId).Count() ?? 0));
            Put(segment, ActionKey(Copy(label, 11.5, active ? Text : Sub, 600), label, () =>
            {
                _browseCards = browse; _filterAssets = 0; _assetLimit = 36; _shelfText = ""; RefreshShelf();
            }, 0, 21, active ? Chrome : Well, 6), i);
        }
        Put(tabs, Glyph("folder", Ui("打开素材所在文件夹"), () => OpenMediaFolder(), 14, 23, Sub), 2);
        if(_browseCards){StudioShelf(body);return;}
        var filters = Put(body, Matrix([-1, -1, -1, -1, -1, -1]), 0, 1);
        filters.Margin = new Thickness(9, 0, 9, 6);
        string[] labels = [Ui("全部"), Ui("录制"), Ui("视频"), Ui("图片"), Ui("音频"), Ui("动效")];
        for (int i = 0; i < labels.Length; i++)
        {
            int n = i; bool active = _filterAssets == i;
            Put(filters, ActionKey(Copy(labels[i], 10.4, active ? Blue : Sub, 610), labels[i], () => { _filterAssets = n; _assetLimit = 36; RefreshShelf(); }, 0, 22, active ? Tint : Chrome, 5), i);
        }
        var list = Rail(9, true);
        list.Margin = new Thickness(10, 4, 10, 10);
        var scroller = Put(body, new ScrollViewer
        {
            Content = list,
            HorizontalScrollMode = ScrollMode.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        }, 0, 3);
        void Populate()
        {
            list.Children.Clear();
            var visible = data.Where(item => (_filterAssets == 0 || item.Type == labels[_filterAssets]) &&
                item.Name.Contains(_shelfText, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (visible.Length == 0)
            {
                list.Children.Add(Tip(Ready ? Ui("此分类还没有匹配的素材。") : Ui("导入录屏、视频或工程即可开始剪辑。")));
                list.Children.Add(Word(Ui("导入视频"), Ui("导入视频"), () => _ = ChooseFiles(true), 0, fill: Tint));
                if (!Ready) list.Children.Add(Word(Ui("摄像头口播"), Ui("打开提词器与相机"), () => _ = RecordCamera(), 0, fill: Well));
            }
            int count = Math.Min(_assetLimit, visible.Length);
            StackPanel? row = null;
            int w = _cardWidth;
            int cols = _listAssets ? 1 : Math.Max(1, (int)((Math.Max(218, _body.ColumnDefinitions[1].Width.Value) - 14) / (w + 7)));
            for (int i = 0; i < count; i++)
            {
                var entry = visible[i];
                if (i % cols == 0) { row = Rail(7); list.Children.Add(row); }
                var tile = Matrix(_listAssets ? [59, -1, 19] : null, _listAssets ? null : [0, 22]);
                tile.Width = _listAssets ? 187 : w;
                int width = _listAssets ? 55 : w;
                var visual = Tile(entry.Type == Ui("动效") ? 0xE4E4E6u : 0xE8EBF0u, 8);
                visual.Width = width; visual.Height = Math.Round(width * .62);
                visual.BorderThickness = new Thickness(.65); visual.BorderBrush = ColorOf(Faint);
                var preview = Matrix();
                if (entry.Thumbnail != null)
                {
                    var image = Put(preview, new Image { Source = entry.Thumbnail, Stretch = entry.Type == Ui("动效") ? Stretch.Uniform : Stretch.UniformToFill });
                    if (entry.Type == Ui("动效")) image.Margin = new Thickness(5);
                }
                else Put(preview, Mark(entry.Type == Ui("音频") ? "wave" : "media", 20, Sub));
                visual.Child = preview;
                if (entry.Duration != "")
                {
                    var stamp = Put(preview, Tile(0x101520, 4)); stamp.Background = ColorOf(0x101520, 172);
                    stamp.HorizontalAlignment = HorizontalAlignment.Left; stamp.VerticalAlignment = VerticalAlignment.Top;
                    stamp.Padding = new Thickness(3, 1, 3, 1); stamp.Margin = new Thickness(2); stamp.Child = Copy(entry.Duration, 9, White, 630);
                }
                Put(tile, ActionKey(visual, entry.Name, entry.Select, width, visual.Height));
                if (entry.VideoAsset is { } videoAsset)
                {
                    tile.RightTapped += (_, e) =>
                    {
                        var flyout = InterfaceMotion.Menu();
                        void AddMenu(string text, Action run)
                        {
                            var mi = new MenuFlyoutItem { Text = text };
                            mi.Click += (_, _) => { flyout.Hide(); run(); };
                            flyout.Items.Add(mi);
                        }
                        AddMenu(Ui("定位到首个片段"), entry.Select);
                        AddMenu(Ui("追加整段到末尾"), entry.Add);
                        AddMenu(Ui("选段追加…"), () => _ = AppendRangeDialogAsync(videoAsset));
                        flyout.ShowAt(tile, e.GetPosition(tile));
                        e.Handled = true;
                    };
                }
                if (entry.AudioPath is { } audioPath)
                {
                    tile.RightTapped+=(_,e)=>
                    {
                        var flyout=InterfaceMotion.Menu();
                        var item=new MenuFlyoutItem {Text=Ui("波形选段与试听…")};
                        item.Click+=(_,_)=>_=AudioRangeAsync(audioPath);
                        flyout.Items.Add(item);
                        flyout.ShowAt(tile,e.GetPosition(tile)); e.Handled=true;
                    };
                }
                if (_listAssets)
                {
                    Put(tile, Copy(entry.Name, 11.5, Text, 560), 1);
                    if (entry.AudioPath is { } ap)
                    {
                        bool playing = string.Equals(BaiCut.Media.Windows.InteractionAudio.AuditioningPath, ap, StringComparison.OrdinalIgnoreCase);
                        var btns = Rail(2);
                        btns.Children.Add(Glyph(playing ? "\uE71A" : "play", playing ? Ui("停止试听") : Ui("试听 ") + entry.Name, () =>
                        {
                            BaiCut.Media.Windows.InteractionAudio.AuditionFile(ap, () => DispatcherQueue.TryEnqueue(RefreshShelf));
                            Populate();
                        }, 11, 18, playing ? Blue : Sub));
                        btns.Children.Add(Glyph("plus", Ui("添加 ") + entry.Name, entry.Add, 13, 18, Sub));
                        tile.ColumnDefinitions[2].Width = new GridLength(40);
                        Put(tile, btns, 2);
                    }
                    else Put(tile, Glyph("plus", Ui("添加 ") + entry.Name, entry.Add, 13, 18, Sub), 2);
                }
                else
                {
                    var under = Put(tile, Matrix(entry.AudioPath != null ? [-1, 16, 16] : [-1, 16]), 0, 1);
                    Put(under, Copy(entry.Name, 10.7, Text, 570));
                    if (entry.AudioPath is { } ap)
                    {
                        bool playing = string.Equals(BaiCut.Media.Windows.InteractionAudio.AuditioningPath, ap, StringComparison.OrdinalIgnoreCase);
                        Put(under, Glyph(playing ? "\uE71A" : "play", playing ? Ui("停止试听") : Ui("试听 ") + entry.Name, () =>
                        {
                            BaiCut.Media.Windows.InteractionAudio.AuditionFile(ap, () => DispatcherQueue.TryEnqueue(RefreshShelf));
                            Populate();
                        }, 10, 16, playing ? Blue : Sub), 1);
                        Put(under, Glyph("plus", Ui("添加 ") + entry.Name, entry.Add, 14, 16, Sub), 2);
                    }
                    else Put(under, Glyph("plus", Ui("添加 ") + entry.Name, entry.Add, 14, 16, Sub), 1);
                }
                row!.Children.Add(tile);
            }
            if (count < visible.Length) list.Children.Add(Word(Ui("显示更多"), Ui("继续加载素材"), () => { _assetLimit += 36; Populate(); }, 0, fill: Well));
        }
        if (_showShelfSearch)
        {
            var query = Put(body, InlineText(_shelfText, Ui("查找素材")), 0, 2); query.Margin = new Thickness(10, 0, 10, 5);
            query.TextChanged += (_, _) => { _shelfText = query.Text; Populate(); };
            query.Loaded += (_, _) => {query.Focus(FocusState.Programmatic);query.SelectAll();};
            query.KeyDown+=(_,e)=>
            {
                if(e.Key!=Windows.System.VirtualKey.Escape)return;
                e.Handled=true;_showShelfSearch=false;_shelfText="";RefreshShelf();
            };
        }
        var tools = Put(body, Matrix([24, 24, 22, -1, 22, 23]), 0, 4);
        tools.BorderBrush = ColorOf(Faint); tools.BorderThickness = new Thickness(0, 1, 0, 0); tools.Padding = new Thickness(8, 4, 8, 5);
        Put(tools, Glyph("grid", Ui("网格视图"), () => { _listAssets = false; RefreshShelf(); }, 14, 23, Text, _listAssets ? Chrome : Well));
        Put(tools, Glyph("\uEA37", Ui("列表视图"), () => { _listAssets = true; RefreshShelf(); }, 13, 23, Sub, _listAssets ? Well : Chrome), 1);
        var slider = Slim(53, 142, _cardWidth);
        Put(tools, Glyph("minus", Ui("缩小缩略图"), () => slider.Value = Math.Max(slider.Minimum, slider.Value - 12), 13, 21, Sub), 2);
        Put(tools, TrackControl(slider), 3);
        Put(tools, Glyph("plus", Ui("放大缩略图"), () => slider.Value = Math.Min(slider.Maximum, slider.Value + 12), 13, 21, Sub), 4);
        var redraw = DispatcherQueue.CreateTimer(); redraw.Interval = TimeSpan.FromMilliseconds(75); redraw.IsRepeating = false;
        redraw.Tick += (_, _) => { if (body.IsLoaded) Populate(); };
        slider.ValueChanged += (_, e) => { _cardWidth = (int)e.NewValue; redraw.Stop(); redraw.Start(); };
        Button more = null!;
        more = Put(tools, Glyph("\uE712", Ui("添加素材"), () => Menu(more, ImportOptions()), 13, 21, Sub), 5);
        Populate();
    }

    private async Task AppendRangeDialogAsync(BaiCut.Media.Windows.VideoAsset asset)
    {
        if (!Ready || _dialog || _clipLocked) return;
        _dialog = true;
        try
        {
            double maxSec = Math.Max(0.2, asset.Duration / 90_000d);
            var startSlider = new Slider { Header = Ui("入点（秒）"), Minimum = 0, Maximum = maxSec - 0.1, StepFrequency = 0.1, Value = 0 };
            var endSlider = new Slider { Header = Ui("出点（秒）"), Minimum = 0.1, Maximum = maxSec, StepFrequency = 0.1, Value = maxSec };
            var summary = Copy("", 12, AccentBlue, 580);
            void Refresh()
            {
                if (endSlider.Value <= startSlider.Value + 0.05) endSlider.Value = Math.Min(maxSec, startSlider.Value + 0.1);
                long s = (long)Math.Round(startSlider.Value * 90_000);
                long e = (long)Math.Round(endSlider.Value * 90_000);
                summary.Text = UiF($"{Stamp(s, true)} – {Stamp(e, true)}  （共 {(e - s) / 90_000d:0.0} 秒）");
            }
            startSlider.ValueChanged += (_, _) => Refresh();
            endSlider.ValueChanged += (_, _) => Refresh();
            Refresh();

            var panel = Rail(10, true);
            panel.Width = 330;
            panel.Children.Add(Copy(Path.GetFileName(asset.Path), 12.5, Text, 600));
            panel.Children.Add(startSlider);
            panel.Children.Add(endSlider);
            panel.Children.Add(summary);
            var dlg = new ContentDialog
            {
                XamlRoot = _root.XamlRoot,
                Title = Ui("选段追加到时间线"),
                Content = panel,
                PrimaryButtonText = Ui("追加"),
                CloseButtonText = Ui("取消"),
                DefaultButton = ContentDialogButton.Primary
            };
            if (await dlg.ShowAsync() != ContentDialogResult.Primary) return;
            long startTicks = Math.Clamp((long)Math.Round(startSlider.Value * 90_000), 0, asset.Duration - 3000);
            long endTicks = Math.Clamp((long)Math.Round(endSlider.Value * 90_000), startTicks + 3000, asset.Duration);
            long prevEnd = Edit.Duration;
            _session!.AppendRange(asset.Id, asset.Duration, startTicks, endTicks - startTicks, asset.Pointer?.Default);
            Changed(prevEnd);
            Notify(UiF($"已追加选段（{(endTicks - startTicks) / 90_000d:0.0} 秒）。"));
        }
        finally { _dialog = false; }
    }
}

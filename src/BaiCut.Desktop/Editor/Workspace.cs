using System.Diagnostics;
using System.Runtime.InteropServices;
using BaiCut.Core;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Path = System.IO.Path;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private readonly Grid _bin = Matrix(rows: [38, -1]);
    private readonly Grid _binBody = new();
    private readonly TextBlock _binTitle = Copy("", InterfaceStyle.Heading, Text, 650);
    private readonly Grid _railBox = Matrix(rows: [-1, 0]);
    private readonly Grid _header = Matrix([0, -1, 0]);
    private readonly List<FrameworkElement> _compactHide = [];
    private Button _presetButton = null!, _prefsButton = null!, _appearanceButton = null!, _showInspector = null!;
    private readonly StackPanel _pageList = Rail(8,true);
    private readonly Grid _pageIndicator = new()
    {
        Width=54, VerticalAlignment=VerticalAlignment.Top, HorizontalAlignment=HorizontalAlignment.Center,
        IsHitTestVisible=false, Visibility=Visibility.Collapsed, Margin=new Thickness(0,9,0,0)
    };
    private readonly Dictionary<Inspector,(Shape? Icon,TextBlock? Label)> _pageFaces=[];
    private int _pageHeight=55;
    private bool _compactRail,_showRailTitles=true;
    private static (Inspector Page, string Label, string Symbol)[] Pages => UiOptions<(Inspector Page, string Label, string Symbol)[]>(static () => [
        (Inspector.Library,Ui("素材"),"media"),(Inspector.Titles,Ui("标题"),"titles"),
        (Inspector.Captions,Ui("字幕"),"captions"),(Inspector.Soundtrack,Ui("配乐"),"sound"),(Inspector.Assistant,Ui("助手"),"sparkle")
    ]);

    [DllImport("user32.dll", EntryPoint = "ReleaseCapture")] private static extern bool ReleaseDrag();
    [DllImport("user32.dll", EntryPoint = "SendMessageW")] private static extern nint SystemMove(nint hwnd, uint msg, nint action, nint data);

    private void ToggleMax()
    {
        if (AppWindow.Presenter is not OverlappedPresenter p) return;
        if (p.State == OverlappedPresenterState.Maximized) p.Restore(); else p.Maximize();
    }

    private StackPanel WindowLamps()
    {
        var window = Rail(1);
        var controls = new List<(Ellipse Dot, uint Tone)>();
        void Lamp(string label, uint color, Action run)
        {
            var dot = new Ellipse { Width = 10.5, Height = 10.5, Fill = ColorOf(0xC2C3C5) };
            controls.Add((dot, color));
            var b = ActionKey(dot, label, run, 16, 27, Chrome, 5);
            b.BorderBrush = null;
            window.Children.Add(b);
        }
        Lamp(Ui("关闭"), 0xFF6059, Close);
        Lamp(Ui("最小化"), 0xFFBD44, () => { if (AppWindow.Presenter is OverlappedPresenter p) p.Minimize(); });
        Lamp(Ui("最大化或还原"), 0x29C941, ToggleMax);
        window.PointerEntered += (_, _) => { foreach (var (dot, color) in controls) dot.Fill = ColorOf(color); };
        window.PointerExited += (_, _) => { foreach (var (dot, _) in controls) dot.Fill = ColorOf(0xC2C3C5); };
        window.Margin = new Thickness(0, 0, 9, 0);
        return window;
    }

    private Image _brandIcon = null!;
    private Image? _catalogIcon;
    private void ShowIntroduction(bool replay = false) =>
        FirstLaunchIntroduction.Offer(this, _catalogWindow == null ? _brandIcon : _catalogIcon, _dark, replay);

    private void BuildHeader()
    {
        Put(_root, _header);
        _header.BorderBrush = ColorOf(Faint);
        _header.BorderThickness = new Thickness(0, 0, 0, 1);
        _header.Background = ColorOf(Chrome);
        var left = Put(_header, Rail(4));
        left.Margin = new Thickness(9, 0, 0, 0);
        left.Children.Add(WindowLamps());
        left.Children.Add(_brandIcon = BaiCutBrand.Logo(18));
        _title.MaxWidth = 192;
        _title.Margin = new Thickness(6, 0, 2, 0);
        left.Children.Add(_title);
        Button files = null!;
        _fileButton = files = Glyph("down", Ui("文件与工程"), () => Menu(files, FileMenu()), 12, 21);
        left.Children.Add(files);
        left.Children.Add(Glyph("\uE70F", Ui("重命名项目"), () => _ = RenameProject(), 16, 26, BodyInk));
        left.Children.Add(Glyph("folder", Ui("打开视频或工程  Ctrl+O"), () => _ = ChooseFiles(false), 16, 26, BodyInk));
        _saveKey = Glyph("\uE74E", Ui("保存工程  Ctrl+S"), () => _ = SaveProject(), 14, 26, BodyInk);
        left.Children.Add(_saveKey);
        left.Children.Add(Glyph("\uECA5", Ui("项目库   Ctrl+Shift+O"), () => OpenCatalog(), 15, 26, Sub));
        var drag = Put(_header, new Grid { Background = ColorOf(Chrome, 0) }, 1);
        _status.Margin = new Thickness(7, 0, 0, 0);
        drag.Children.Add(_status);
        drag.Children.Add(BoardSwitch(false,()=>_=OpenBoard(),()=>{}));
        drag.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(drag).Properties.IsLeftButtonPressed) return;
            e.Handled = true;
            var now = Environment.TickCount64;
            if (now - _lastDrag < 320) { _lastDrag = 0; ToggleMax(); return; }
            _lastDrag = now;
            ReleaseDrag();
            SystemMove(_hwnd, 0x0112, 0xF012, 0);
        };

        var right = Put(_header, Rail(3), 2); right.Margin = new Thickness(0, 0, 10, 0);
        _presetButton = Labeled("layers", Ui("场景预设"), Ui("选择场景预设"), () => ChooseScene(_presetButton), 93, 29, Text, null, 17);
        right.Children.Add(_presetButton); _needsMedia.Add(_presetButton);
        _appearanceButton = Glyph("\uE706", Ui("切换浅色或深色"), ToggleAppearance, 16, 28, BodyInk);
        right.Children.Add(_appearanceButton);
        var reset = Glyph("trash", Ui("关闭当前工程并回到素材页，不删除文件"), () => _ = CloseEdit(), 15, 27, Sub);
        right.Children.Add(reset); _needsMedia.Add(reset); _compactHide.Add(reset);
        right.Children.Add(Glyph("sliders", Ui("剪辑设置"), () => _ = EditorPreferences(), 16, 28, BodyInk));
        _showInspector = Glyph("sideRight", Ui("展开检查器"), () => { _hideRight = false; if (_root.ActualWidth < WorkspaceLayout.MinimumBoth) _shelf = null; FitWorkspace(); DrawInspector(); }, 16, 27);
        _showInspector.Visibility = Visibility.Collapsed; right.Children.Add(_showInspector);
        right.Children.Add(Line(true));
        _prefsButton = Labeled("\uE945", Ui("导出偏好"), Ui("选择导出格式与质量"), () => _ = ExportPreferences(), 84, 30, BodyInk, null, 14);
        _compactHide.Add(_prefsButton);
        right.Children.Add(_prefsButton);
        _exportKey = Labeled("export", Ui("导出"), Ui("导出 MP4 或音频  Ctrl+E"), () => _ = ExportDialog(), 66, 30, White, Blue, 16, 12);
        right.Children.Add(_exportKey);
    }

    private long _lastDrag;
    private IEnumerable<(string Label, Action Run)> FileMenu()
    {
        yield return (Ui("创作板     Ctrl+Shift+B"),()=>_=OpenBoard());
        yield return (Ui("新建项目     Ctrl+N"),()=>_=CreateBlank());
        yield return (Ui("项目库     Ctrl+Shift+O"), () => OpenCatalog());
        yield return (_workspaceBridge==null?Ui("连接外部助手 · MCP"):Ui("查看方案并断开 MCP"),()=>_=OpenEndpoint());
        yield return (Ui("打开视频或工程     Ctrl+O"), () => _ = ChooseFiles(false));
        yield return (Ui("导入 Mac 工程文件夹…"), () => _ = PickDogProject());
        yield return (Ui("追加视频或工程     Ctrl+I"), () => _ = ChooseFiles(true));
        if(Ready) yield return (Ui("追加 Mac 工程…"), () => _ = PickDogProject(true));
        foreach (var copy in InterruptedEdits())
            yield return (Ui("恢复未保存的剪辑    ") + copy.LastWriteTime.ToString("MM/dd HH:mm"), () => _ = ImportMany([copy.FullName]));
        if (Ready)
        {
            yield return (Ui("保存     Ctrl+S"), () => _ = SaveProject());
            yield return (Ui("另存工程     Ctrl+Shift+S"), () => _ = SaveProject(true));
            if(_project is { } project)
                yield return (Ui("打开工程所在目录"),()=>{try{Process.Start(new ProcessStartInfo(Path.GetDirectoryName(project)!){UseShellExecute=true});}catch(Exception error){Notify(error.Message);}});
            yield return (Ui("整理工程与素材到文件夹…"), () => _ = CollectProjectDialog());
            yield return (Ui("导出选中范围     Alt+X"), () => _ = ExportDialog(true));
            yield return (Ui("打开所在目录"), () => { try { Process.Start(new ProcessStartInfo(_folder) { UseShellExecute = true }); } catch (Exception ex) { Notify(ex.Message); } });
        }
        if (_prefsButton.Visibility != Visibility.Visible) yield return (Ui("导出偏好…"), () => _ = ExportPreferences());
        yield return (LanguageLabel+"     ·     Language",SwitchLanguage);
        yield return (Ui("使用帮助     F1"), ShowEditorHelp);
        yield return (Ui("键盘快捷键     Ctrl+/"), () => _ = Help());
    }

    private async Task CloseEdit()
    {
        if (!Ready || _dialog || !await CanLeave()) return;
        PausePlayback();
        ++_revision; ReleasePlayer(); ResetThumbnails(); ClearPoster();
        _session = null; _savedState = null; _project = null; _projectSetup=null; _position = 0; _name = Ui("新建剪辑");
        _assets.Clear(); _tracks.Clear(); _importedMedia.Clear(); _clicks.Clear(); _paths.Clear(); _clipboardClip = null;
        _compareOriginal = false;
        if (_compareKey != null) { _compareKey.Background = ColorOf(Chrome); _compareKey.Content = Copy(Ui("对比"), 11, Sub, 600); }
        _compareBadge.Visibility = Visibility.Collapsed;
        _shelf = null; _tab = Inspector.Canvas; _folder = RecorderSettings.DefaultFolder();
        ResetConversation();
        UpdateEditor();
        GC.Collect(1, GCCollectionMode.Optimized);
    }

    private void ToggleAppearance()
    {
        _dark = !_dark; _night = _dark;
        _root.RequestedTheme = _dark ? ElementTheme.Dark : ElementTheme.Light;
        foreach (var pair in Brushes) pair.Value.Color = Paint(Palette(pair.Key.Color), pair.Key.Alpha);
        _appearanceButton.Content = Symbol(_dark ? "\uE708" : "\uE706", 15);
        SavePreferences();
        DrawInspector(); DrawTimeline();
    }

    private void BuildNav()
    {
        Put(_body, _railBox);
        _railBox.BorderBrush = ColorOf(Faint);
        _railBox.BorderThickness = new Thickness(0, 0, 1, 0);
        _railBox.Background = ColorOf(_dark ? Chrome : White);
        var list = _pageList;
        var pages = new Grid();
        var plate = Tile(Tint,InterfaceStyle.GroupRadius);
        plate.Width=46;
        var stripe=Tile(AccentBlue,1.5);
        stripe.HorizontalAlignment=HorizontalAlignment.Left;
        stripe.Width=2.5;stripe.Height=17;
        _pageIndicator.Children.Add(plate);
        _pageIndicator.Children.Add(stripe);
        pages.Children.Add(_pageIndicator);
        pages.Children.Add(list);
        var wrap = Put(_railBox, new ScrollViewer
        {
            Content = pages,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            HorizontalScrollMode = ScrollMode.Disabled
        });
        list.Margin = new Thickness(0, 9, 0, 9);
        wrap.SizeChanged+=(_,args)=>FitRail(args.NewSize.Height);
        foreach (var (page, label, icon) in Pages)
        {
            var button = ActionKey(new Grid(), label, () =>
            {
                if (_shelf == page) { _shelf = null; DrawInspector(); }
                else SwitchTab(page,fromRail:true);
            }, 54, _pageHeight, radius:InterfaceStyle.GroupRadius);
            button.Padding=new Thickness(4,0,4,0);
            list.Children.Add(button); _nav.Add(page, button);
        }
        var bottom = Put(_railBox, Rail(4, true), 0, 1);
        bottom.Margin = new Thickness(0, 0, 0, 8);
        bottom.Children.Add(Glyph("\uE7C8", Ui("打开录制条"), StartRecorder, 17, 34, AccentBlue));
        Button panels = null!;
        panels = Glyph("projects", Ui("轨道与画布"), () => Menu(panels, PanelMenu()), 17, 34, BodyInk);
        bottom.Children.Add(panels);
        Put(_body, _bin, 1);
        ClipPage(_bin);
        ClipPage(_inspector);
        _bin.Background = ColorOf(Chrome);
        _bin.BorderBrush = ColorOf(Faint); _bin.BorderThickness = new Thickness(0, 0, 1, 0);
        var head = Put(_bin, Matrix([-1, 0]));
        head.Padding = new Thickness(12, 0, 9, 0); head.BorderThickness = new Thickness(0, 0, 0, 1); head.BorderBrush = ColorOf(Faint);
        BuildShelfHeader(head);
        Put(head, Glyph("sidebar", Ui("收起侧栏"), () => { _shelf = null; DrawInspector(); }, 15, 24), 1);
        Put(_bin, _binBody, 0, 1);
    }

    private IEnumerable<(string Label, Action Run)> PanelMenu()
    {
        yield return (Ui("画布与场景"), () => { _shelf = null; SwitchTab(Inspector.Canvas); });
        yield return (Ui("片段"), () => SwitchTab(Inspector.Clip));
        yield return (Ui("画中画与配音"), () => SwitchTab(Inspector.Layers));
        yield return (Ui("画面与时间"), () => SwitchTab(Inspector.Effects));
        yield return (Ui("声音"), () => SwitchTab(Inspector.Audio));
        yield return (Ui("标记"), () => SwitchTab(Inspector.Marks));
        yield return (Ui("助手     Ctrl+K"), () => SwitchTab(Inspector.Assistant));
    }

    private Inspector? _activePage;
    private bool _railReady;
    // The two fixed utility buttons have their own grid row. Fit only the
    // five shelf buttons to the space left above it, including at 840 x 600.
    private void FitRail(double height)
    {
        if(height<1||_nav.Count==0)return;
        bool compact=height<380;
        int gap=compact?4:8;
        int cell=Math.Clamp((int)Math.Floor((height-18-gap*(_nav.Count-1))/_nav.Count),30,55);
        bool titles=cell>=(compact?35:39);
        if(_pageHeight==cell&&_compactRail==compact&&_showRailTitles==titles)return;
        _pageHeight=cell;_compactRail=compact;_showRailTitles=titles;
        _pageList.Spacing=gap;
        _railReady=false;
        DrawRailButtons();
    }

    private int _indicatorIndex = -1;

    // AppSelectionIndicator: move the background, never the hit targets.
    // Reparse the line paths only at a size breakpoint or language change.
    private void DrawRailButtons()
    {
        if(_railReady && _activePage==_shelf)return;
        var pages=Pages;
        int selected=-1;
        for(int i=0;i<pages.Length;i++)
        {
            var (page,label,icon)=pages[i];
            bool active=page==_shelf;
            if(active)selected=i;
            if(_railReady && !active && _activePage!=page)continue;
            var key=_nav[page];
            var tone=active?AccentBlue:BodyInk;
            if(!_railReady)
            {
                key.Height=_pageHeight;
                var content=Rail(_compactRail?2:4,true);
                var glyph=Mark(icon,_compactRail?18:21,tone,out var outline);
                glyph.HorizontalAlignment=HorizontalAlignment.Center;
                content.Children.Add(glyph);
                TextBlock? caption=null;
                if(_showRailTitles)
                {
                    caption=Copy(label,10.5,tone);
                    caption.LineHeight=13;
                    caption.HorizontalAlignment=HorizontalAlignment.Center;
                    content.Children.Add(caption);
                }
                _pageFaces[page]=(outline,caption);
                key.Content=content;
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(key,label);
                ToolTipService.SetToolTip(key,label);
            }
            var face=_pageFaces[page];
            if(face.Icon is { } ink)
            {
                ink.Stroke=ForegroundInk(tone);
                if(ink.Fill!=null)ink.Fill=ColorOf(tone,32);
            }
            if(face.Label is { } name)
            {
                name.Foreground=ForegroundInk(tone);
                name.FontWeight=new Windows.UI.Text.FontWeight{Weight=InterfaceStyle.Weight(active?650:500)};
            }
            key.BorderBrush=active?null:ColorOf(Text,31);
        }
        _pageIndicator.Height=_pageHeight;
        _pageIndicator.Visibility=selected<0?Visibility.Collapsed:Visibility.Visible;
        if(selected>=0)
        {
            bool animate=_railReady && _indicatorIndex>=0 && _pageIndicator.IsLoaded;
            InterfaceMotion.Follow(_pageIndicator,selected*(_pageHeight+_pageList.Spacing),animate);
        }
        _indicatorIndex=selected;
        _activePage=_shelf;
        _railReady=true;
    }

    private void UpdateRail()
    {
        int previous=_indicatorIndex;
        var previousPage=_activePage;
        DrawRailButtons();
        _railBox.Background=ColorOf(_dark?Chrome:White);
        _saveKey.Visibility = Dirty ? Visibility.Visible : Visibility.Collapsed;
        _imports.Visibility = _shelf == Inspector.Library ? Visibility.Visible : Visibility.Collapsed;
        FitWorkspace();
        RefreshShelf();
        if(previousPage!=_shelf && _shelf!=null && _bin.Visibility==Visibility.Visible)
            InterfaceMotion.Page(_binBody,_indicatorIndex-previous);
    }

    private void SwitchTab(Inspector tab,bool fromRail=false)
    {
        var previous=_tab;
        _hideRight = false;
        if (_root.ActualWidth < WorkspaceLayout.MinimumBoth && !Pages.Any(v => v.Page == tab)) _shelf = null;
        _framingClip = null;
        if (tab is Inspector.Captions or Inspector.Library or Inspector.Assistant or Inspector.Soundtrack or Inspector.Titles) _shelf = tab;
        if (Ready && tab is Inspector.Effects or Inspector.Captions or Inspector.Titles)
        {
            PausePlayback();
            int selected = Edit.Find(_position);
            _session!.Select(selected);
        }
        _tab = tab switch
        {
            Inspector.Library => Inspector.Canvas,
            Inspector.Soundtrack => Inspector.Audio,
            _ => tab
        };
        DrawInspector();
        if(!fromRail || !RefreshRailSelection(previous))DrawTimeline();
        DialogueUI(true);
        PaintCards(true);
    }

    private static void ClipPage(Grid host)
    {
        var bounds=new RectangleGeometry();
        host.Clip=bounds;
        host.SizeChanged+=(_,e)=>bounds.Rect=new Windows.Foundation.Rect(0,0,e.NewSize.Width,e.NewSize.Height);
    }

    private void FitWorkspace()
    {
        if (_closed || _root.ActualWidth < 1) return;
        double w = _root.ActualWidth, h = _root.ActualHeight;
        bool hasBin = _shelf != null && !_focusMode;
        double? requested = _libraryWidth ?? (_shelf switch
        {
            Inspector.Assistant => Math.Clamp(w * .247,276,372),
            Inspector.Captions => Math.Clamp(w * .188,220,316),
            _ => (double?)null
        });
        var layout = WorkspaceLayout.Fit(w,h,hasBin,!_hideRight && !_focusMode,requested,_inspectorWidth,_customTimeline);
        _root.RowDefinitions[0].Height = new GridLength(WorkspaceLayout.TitleHeight(w));
        _stage.Margin = new Thickness(17, Math.Clamp(h * .034,15,28), 17, 12);
        bool right = layout.Inspector > 0;
        _title.MaxWidth = Math.Clamp(w - 770, 86, 217);
        _status.Visibility = w >= 1190 && Dirty ? Visibility.Visible : Visibility.Collapsed;
        foreach (var item in _compactHide) item.Visibility = w < 970 ? Visibility.Collapsed : Visibility.Visible;
        _railBox.Visibility = _focusMode ? Visibility.Collapsed : Visibility.Visible;
        _bin.Visibility = hasBin ? Visibility.Visible : Visibility.Collapsed;
        _inspector.Visibility = right ? Visibility.Visible : Visibility.Collapsed;
        _showInspector.Visibility = right || _focusMode ? Visibility.Collapsed : Visibility.Visible;
        _body.ColumnDefinitions[0].Width = new GridLength(_focusMode ? 0 : WorkspaceLayout.Rail);
        _body.ColumnDefinitions[1].Width = new GridLength(layout.Library);
        _body.ColumnDefinitions[3].Width = new GridLength(layout.Inspector);
        _root.RowDefinitions[3].Height = new GridLength(_focusMode ? 0 : layout.Timeline);
        _root.RowDefinitions[2].Height = new GridLength(_focusMode ? 0 : 2);
        _leftHandle.Visibility = _bin.Visibility;
        _rightHandle.Visibility = _inspector.Visibility;
        _rowHandle.Visibility = _focusMode ? Visibility.Collapsed : Visibility.Visible;
        FitTransport();
    }
}

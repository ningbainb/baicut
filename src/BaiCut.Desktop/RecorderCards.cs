using System.Diagnostics;
using BaiCut.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Media.Editing;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace BaiCut.Desktop;

internal sealed partial class RecorderWindow
{
    private const int FileControlsLeft=92, CameraControlsLeft=114;
    private static Button PlaceSwitch(Canvas card,Button toggle,double rowTop,double rowHeight)
    {
        // The switch's visual track is inset by two points within its hit area.
        return Place(card,toggle,card.Width-20-toggle.Width+2,rowTop+(rowHeight-toggle.Height)/2);
    }

    private void TitleRow(Canvas card, string text, Action close)
    {
        var label = Label(text, InterfaceStyle.PageTitle, TextInk, 650);
        var slot = new Grid { Width = card.Width - 78, Height = 32 };
        label.HorizontalAlignment = HorizontalAlignment.Left;
        slot.Children.Add(label);
        Place(card, slot, 20, 12);
        Place(card, Key(Icon("close", Secondary, 14), 24, 24, Ui("关闭"), close, Well, Wash, 12),
            card.Width - 44, 16);
    }

    private void Divider(Canvas card, int top) =>
        Place(card, Box(card.Width - 40, 1, .5, Hairline), 20, top);

    private Grid TextSlot(string text, double width, double height, double size = 13, Brush? color = null,
        int weight = 500, HorizontalAlignment alignment = HorizontalAlignment.Left)
    {
        var grid = new Grid { Width = width, Height = height };
        var label = Label(text, size, color, weight);
        label.HorizontalAlignment = alignment;
        grid.Children.Add(label);
        grid.IsHitTestVisible = false;
        return grid;
    }

    private (string Caption, int From)? _slidingSegment;
    private (string Title, bool From)? _slidingToggle;

    private void Segment(Canvas card, int top, string caption, int left, string[] labels, int selected, Action<int> change)
    {
        if(caption.Length>0)Place(card, TextSlot(caption, left - 25, 33, English ? InterfaceStyle.Control : InterfaceStyle.Heading), 20, top);
        int width = (int)card.Width - left - 20;
        Place(card, Box(width, 33, 10, Well), left, top);
        double stride = (width - 5d) / labels.Length;
        if ((uint)selected < labels.Length)
        {
            var pill = Row(stride, 30);
            pill.IsHitTestVisible = false;
            Place(pill, Box(stride, 28.5, 8, Ink(0x000000, 20)), 0, 1);
            Place(pill, Box(stride, 28, 8, Surface), 0, 0);
            Place(card, pill, left + 2.5 + stride * selected, top + 2.5);
            if (_slidingSegment is { } slide && slide.Caption == caption && (uint)slide.From < labels.Length)
                InterfaceMotion.Slide(pill, (slide.From - selected) * stride);
        }
        for (int index = 0; index < labels.Length; index++)
        {
            int n = index;
            bool active = n == selected;
            double x = left + 2.5 + stride * n;
            double font=stride<55||labels[n].Length>=11?12:12.5;
            var button = Key(Label(labels[n], font, active ? TextInk : Secondary, active ? 650 : 500), stride, 28,
                caption + " " + labels[n], () =>
                {
                    _slidingSegment = (caption, selected);
                    change(n);
                    _settings.Save();
                    Render(false);
                }, Empty, active ? Empty : Wash, 8, false);
            Place(card, button, x, top + 2.5);
        }
    }

    private Button Toggle(string title, bool on, Action change)
    {
        var face = Row(34, 21);
        Place(face, Box(34, 21, 10.5, on ? Accent : Ink(Dark ? 0x525257u : 0xDBDBDEu)), 0, 0);
        var thumb = Row(17, 18);
        Place(thumb, Box(17, 17, 8.5, Ink(0x000000, 35)), 0, 1);
        Place(thumb, Box(17, 17, 8.5, Ink(0xFFFFFF)), 0, 0);
        Place(face, thumb, on ? 15 : 2, 2);
        if (_slidingToggle is { } slide && slide.Title == title && slide.From != on)
            InterfaceMotion.Slide(thumb, on ? -13 : 13);
        return Key(face, 38, 30, title + (on ? Ui(" 已开启") : Ui(" 已关闭")), () =>
        {
            _slidingToggle = (title, on);
            change();
        }, Empty, Empty, 10, false);
    }

    private string PointerLabel => _settings.EditablePointer ? _settings.Tracking switch
    {
        LensMode.Clicks => Ui("点击后跟随"),
        LensMode.Continuous => Ui("始终跟随"),
        _ => Ui("可编辑光标")
    } : _settings.Cursor ? Ui("系统光标") : Ui("隐藏光标");
    private void TogglePointerSheet()
    {
        if (Phase == RecorderPhase.Picking) _flow.Cancel();
        _toast = null;
        _sheet = _sheet == Sheet.Pointer ? Sheet.None : Sheet.Pointer;
        Render();
    }
    private Canvas PointerCard()
    {
        var card = Row(309, 390);
        TitleRow(card, Ui("鼠标跟随"), Dismiss);
        void Option(int top, string title, string hint, LensMode? lens, bool system = false)
        {
            bool selected = title == PointerLabel;
            var line = Row(277, 46);
            Place(line, Icon(lens.HasValue && lens != LensMode.CursorOnly ? "cursor" : system ? "monitor" : "cursor", selected ? Accent : Secondary, 17, !system && !lens.HasValue), 7, 14);
            Place(line, TextSlot(title, 210, 22, 13, selected ? Accent : TextInk, 620), 33, 3);
            Place(line, TextSlot(hint, 222, 20, 11.5, Secondary, 460), 33, 23);
            if (selected) Place(line, Icon("check", Accent, 16), 252, 15);
            Place(card, Key(line, 277, 46, title + " · " + hint, () =>
            {
                _settings.Cursor = lens.HasValue || system;
                _settings.Tracking = lens;
                _settings.Save();
                _sheet = Sheet.None;
                _toast = null;
                Render();
            }, selected ? Wash : Empty, Well, 10, false), 16, top);
        }
        Option(51, Ui("点击后跟随"), Ui("点击时放大，跟随移动，停下后缩回"), LensMode.Clicks);
        Option(98, Ui("始终跟随"), Ui("无需点击，镜头随鼠标平滑移动"), LensMode.Continuous);
        Option(145, Ui("可编辑光标"), Ui("只显示独立光标，可在剪辑台开启跟随"), LensMode.CursorOnly);
        Option(192, Ui("系统光标"), Ui("指针直接录进画面"), null, true);
        Option(239, Ui("隐藏光标"), Ui("不录制鼠标或点击"), null);
        Divider(card, 291);
        Place(card, TextSlot(Ui("键盘提示（仅记录组合键）"), 215, 30, 12.2), 20, 298);
        PlaceSwitch(card, Toggle(Ui("键盘提示（仅记录组合键）"), _settings.KeyboardHints, () =>
        {
            _settings.KeyboardHints = !_settings.KeyboardHints;
            _settings.Save();
            Render(false);
        }), 298, 30);
        Place(card, TextSlot(Ui("输入状态与打字节奏"),215,30,12.2),20,332);
        PlaceSwitch(card, Toggle(Ui("输入状态与打字节奏"),_settings.TypingHints,()=>
        {
            _settings.TypingHints=!_settings.TypingHints;
            _settings.Save();Render(false);
        }),332,30);
        Place(card,TextSlot(Ui("依据兼容编辑框的插入光标估算，不读取文字。"),270,20,11,Secondary,450),20,361);
        return card;
    }

    private CancellationTokenSource? _recovering;
    private async void FindTake()
    {
        if(_recovering!=null || _closing || Program.Inspect!=null || Phase!=RecorderPhase.Idle)return;
        using var stop=_recovering=new CancellationTokenSource();
        string folder=_settings.Folder;
        Render(false);
        string? path=null;
        string note=Ui("没有找到可读取的中断录制。原文件已保留。");
        try {path=await Task.Run(()=>BaiCut.Media.Windows.RecordingRecovery.LatestAsync(folder,stop.Token));}
        catch(OperationCanceledException){return;}
        catch(Exception){note=Ui("未能创建恢复副本，请检查保存位置和可用空间。");}
        finally {_recovering=null;}
        if(_closing || Phase!=RecorderPhase.Idle || _sheet!=Sheet.Settings)return;
        Dismiss();
        if(path!=null){Toast(Ui("已找回录制副本，原件保留"));Reveal(path);}
        else ShowError(note);
    }

    private CaptureCodec CurrentCodec=>_settings.Codec;
    private CaptureEncoding EncodingChoice=>CaptureEncoding.Plan(CurrentCodec,(!_phone && _settings.Screen) || _studioMode!=0,_settings.CompactWindow);

    private void SwitchLanguage()
    {
        bool saved=UiText.Switch();
        Render(false);
        if(!saved)Toast(Ui("当前设置生效，但无法写入本机。"));
    }

    private Canvas SettingsCard()
    {
        var card=Row(312,_phone?389:_studioMode==0?532:367);
        TitleRow(card, Ui("录制设置"), Dismiss);
        Place(card, Key(Label(AppUpdates.Available ? Ui("新版本") : Ui("更新"), 12, TextInk, 590), 59, 26, Ui("检查 BaiCut 更新"),
            () => { Dismiss(); UpdateWindow.Open(this, Dark, UpdateBlock); }, Well), 96, 15);
        Place(card, Key(Label(Ui("反馈"), 12, TextInk, 580), 46, 26, Ui("问题反馈"), OpenRecorderFeedback, Well), 159, 15);
        Place(card, Key(Label(Ui("帮助"), 12, Accent, 580), 48, 26, Ui("使用帮助  F1"), OpenRecorderHelp, Wash), 210, 15);
        void Setting(int y,string icon,string name,string detail,bool active,Action open,string? hint=null)
        {
            var row=Row(288,40);
            Place(row,Icon(icon,active?Accent:Secondary,17),8,11.5);
            Place(row,TextSlot(name,108,40),34,0);
            Place(row,TextSlot(detail,113,40,12.5,Secondary,500,HorizontalAlignment.Right),143,0);
            Place(row,Icon("arrow",Muted,13),264,13.5);
            Place(card,Key(row,288,40,hint??name,open),12,y);
        }
        Setting(50,"folder",Ui("文件与画质"),EncodingChoice.Extension[1..].ToUpperInvariant()+" · "+EncodingChoice.Label,false,()=>{_sheet=Sheet.Files;Render(false);});
        if(_phone)Setting(90,"phone",Ui("手机联动"),Ui("连接与取景"),true,Pick);
        else if(_studioMode==1)
        {
            bool enabled=_script.Draft.StudioOpen;
            void ChangeCameraPrompt()
            {
                _script.Change(_script.Draft with {CameraEnabled=!enabled});
                _script.Flush();
                Render(false);
            }
            var camera=Row(238,40);
            Place(camera,Icon("script",enabled?Accent:Secondary,17),8,11);
            Place(camera,TextSlot(Ui("提词器"),168,40),34,0);
            Place(card,Key(camera,238,40,Ui("提词器"),ChangeCameraPrompt),12,90);
            PlaceSwitch(card,Toggle(Ui("口播提词器"),enabled,ChangeCameraPrompt),90,40);
        }
        else Setting(90,"script",Ui("提词器"),PromptOpen?Ui("已开启"):Ui("已关闭"),PromptOpen,TogglePrompt);
        Divider(card,137);
        if (_phone)
        {
            Segment(card,151,Ui("倒计时"),110,[Ui("关"),Ui("3 秒"),Ui("5 秒")],Array.IndexOf(new[]{0,3,5},_settings.Countdown),
                n=>_settings.Countdown=new[]{0,3,5}[n]);
            Segment(card,195,Ui("帧率"),110,["30 fps","60 fps"],_settings.Fps==30?0:1,n=>_settings.Fps=n==0?30:60);
        }
        else if(_studioMode!=0)
        {
            Setting(144,"camera",_studioMode==1?Ui("口播设置"):Ui("设备设置"),Ui("选择输入"),false,Pick);
            Place(card,TextSlot(Ui("确认设备与声音后，点击开始录制。"),282,24,12,Secondary,450),20,187);
        }
        else
        {
            Segment(card, 151, Ui("倒计时"), 110, [Ui("关"), Ui("3 秒"), Ui("5 秒")], Array.IndexOf(new[] { 0, 3, 5 }, _settings.Countdown),
                n => _settings.Countdown = new[] { 0, 3, 5 }[n]);
            Segment(card, 195, Ui("帧率"), 110, ["30 fps", "60 fps"], _settings.Fps == 30 ? 0 : 1,
                n => _settings.Fps = n == 0 ? 30 : 60);
            Setting(241,"cursor",Ui("鼠标跟随"),PointerLabel,_settings.EditablePointer,TogglePointerSheet,Ui("鼠标跟随与光标设置"));
            bool desktop=_settings.Screen && _studioMode==0;
            if(desktop)
            {
                VisibilityRow(card,279,Ui("隐藏桌面文件"),DesktopParts.Files);
                VisibilityRow(card,315,Ui("隐藏任务栏"),DesktopParts.Taskbar);
            }
            else
            {
                Place(card, TextSlot(Ui("显示鼠标与点击"), 228, 34, 12.5), 20, 281);
                PlaceSwitch(card, Toggle(Ui("显示鼠标与点击"), _settings.Cursor, () =>
                {
                    _settings.Cursor = !_settings.Cursor;
                    if (_settings.Cursor) _settings.Tracking ??= LensMode.Clicks;
                    _settings.Save(); Render(false);
                }), 281, 34);
                Place(card, TextSlot(UiF($"{EncodingChoice.Extension[1..].ToUpperInvariant()} · {EncodingChoice.Label}    录制中按 {DefaultStopKey} 停止"), 277, 24, 11.5, Secondary, 450), 20, 357);
            }
            Segment(card,desktop?351:319,Ui("录完后"),110,[Ui("回看"),Ui("创作板"),Ui("精剪")],
                _settings.BoardAfterTake?1:_settings.OpenAfterTake?2:0,
                i=>{_settings.OpenAfterTake=i==2;_settings.BoardAfterTake=i==1;});
        }
        int footer=_phone?287:_studioMode==0?430:265;
        Setting(footer-40,"folder",Ui("下一段存到"),DestinationName(_archiveKey),_archiveKey!="",ChooseDestination);
        Divider(card, footer);
        Place(card, Key(Icon(Dark ? "moon" : "sun", TextInk, 18), 34, 34, Dark ? Ui("切换到浅色") : Ui("切换到深色"),
            () => { _settings.Dark = !Dark; _settings.Save(); Render(false); }), 12, footer+13);
        Place(card, Key(Icon("folder", Secondary, 17), 34, 34, Ui("打开保存目录"), OpenFolder), 50, footer+13);
        Place(card, Key(Label(Ui("剪辑台"), 12.5, Accent, 600), 64, 34, Ui("打开剪辑台"), () => OpenEditor(null), Wash, Well, 10), 88, footer+13);
        Place(card,Key(Label(English?"中":"EN",12.5,TextInk,610),35,34,"English / 简体中文",SwitchLanguage,Well,Wash,10),158,footer+13);
        var exit = Row(86, 30);
        Place(exit, Icon("power", TextInk, 16), 4, 7);
        Place(exit, TextSlot(Ui("退出 BaiCut"), 66, 30, 11.5, TextInk, 600), 23, 0);
        Place(card, Key(exit, 94, 34, Ui("退出 BaiCut"), Quit, Soft, Well, 10, false), 198, footer+13);
        int recoverWidth=_metrics==null?272:167;
        var recover=Row(recoverWidth,32);
        Place(recover,Icon("folder",Accent,15),10,8);
        var recovery=_recovering==null?(_metrics==null?Ui("找回最近一次中断录制"):Ui("找回中断的录制")):Ui("正在查找录制…");
        Place(recover,TextSlot(recovery,recoverWidth-40,32,12.5,Accent,560),36,0);
        Place(card,Key(recover,recoverWidth,32,Ui("在保存位置查找未完成的录制，复制为新文件"),FindTake,Wash,Well,9,false),20,footer+56);
        if(_metrics!=null)
            Place(card,Key(Label(Ui("录制报告"),12.5,Accent,570),96,32,Ui("上次录制报告"),ShowReport,Wash,Well,9,false),196,footer+56);
        return card;
    }

    private Canvas FilesCard()
    {
        bool compactOption=_studioMode==0 && (_phone || !_settings.Screen) && _settings.Codec==CaptureCodec.Hevc;
        int extra=compactOption?46:0;
        var card=Row(312,338+extra+(_studioMode==0?42:0));
        TitleRow(card,Ui("文件与画质"),Dismiss);
        Place(card,Key(Label(Ui("‹  返回"),12.5,Accent,600),62,27,Ui("返回录制设置"),()=>{_sheet=Sheet.Settings; Render(false);},Wash),182,15);
        var path = Row(288, 41);
        Place(path, Icon("folder", Secondary, 16), 8, 12);
        Place(path, TextSlot(Ui("保存位置"), 70, 40), 34, 0);
        Place(path, TextSlot(Path.GetFileName(Path.TrimEndingDirectorySeparator(_settings.Folder)), 144, 40, 12.5,
            Secondary, 550, HorizontalAlignment.Right), 112, 0);
        Place(path, Icon("arrow", Muted, 13), 264, 13);
        Place(card, Key(path, 288, 41, _settings.Folder, () => _ = ChooseFolderAsync()), 12, 51);
        var title=new TextBox
        {
            PlaceholderText=Ui("自动命名"),Text=_takeTitle,FontFamily=InterfaceStyle.TextFace,FontSize=13,Width=272,Height=34,MaxLength=80,
            Background=Soft,Foreground=TextInk,CornerRadius=new CornerRadius(8),BorderThickness=new Thickness(0),
            IsSpellCheckEnabled=false,IsTextPredictionEnabled=false,Padding=new Thickness(11,5,11,5)
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(title,Ui("文件名"));
        title.TextChanged+=(_,_)=>_takeTitle=title.Text;
        Place(card,title,20,98);
        Divider(card,147);
        if(_studioMode>0)
            Segment(card,161,Ui("采集分辨率"),FileControlsLeft,["720p","1080p"],StudioHd?1:0,
                n=>{if(_studioMode==2)_deviceHd=n==1;else _cameraHd=n==1;});
        else
        {
            int[] resolutions = [720, 1080, 1440, 0];
            Segment(card, 161, Ui("分辨率"), FileControlsLeft, ["720p", "1080p", "1440p", Ui("原始")], Array.IndexOf(resolutions, _settings.Resolution),
                n => _settings.Resolution = resolutions[n]);
        }
        bool professional=BaiCut.Media.Windows.ProductionCapture.Available||CurrentCodec==CaptureCodec.ProRes422;
        Segment(card,204,Ui("编码格式"),FileControlsLeft,professional?["H.264","HEVC","ProRes"]:["H.264","HEVC"],
            professional?(int)CurrentCodec:CurrentCodec==CaptureCodec.Hevc?1:0,n=>
            {
                if(n==2&&!BaiCut.Media.Windows.ProductionCapture.Available)
                {Toast(Ui("请安装完整的 ProRes 组件。"));return;}
                _settings.Codec=(CaptureCodec)n;
            });
        if(compactOption)
        {
            Place(card,TextSlot(Ui("窗口录制节省空间"),203,34,13),20,246);
            PlaceSwitch(card,Toggle(Ui("窗口录制节省空间"),_settings.CompactWindow,()=>
            {
                _settings.CompactWindow=!_settings.CompactWindow;
                _settings.Save();Render(false);
            }),246,34);
        }
        if(_studioMode==0)
        {
            Segment(card,247+extra,Ui("录制显卡"),FileControlsLeft,[Ui("高性能优先"),Ui("系统默认")],_settings.UseSystemGpu?1:0,n=>_settings.UseSystemGpu=n==1);
            extra+=42;
        }
        string tip=CurrentCodec==CaptureCodec.ProRes422?Ui("MOV · 422，文件较大，建议 SSD 和 30 fps。"):EncodingChoice.Compact?Ui("保持分辨率和帧率，细节可能略有损失。"):
            _settings.Codec==CaptureCodec.Hevc?Ui("MP4 · 需要设备支持 HEVC 编解码。"):Ui("MP4 · H.264    重名时自动编号");
        Place(card,TextSlot(tip,274,26,12,Secondary),20,247+extra);
        Divider(card,280+extra);
        var archive=Row(288,36);
        Place(archive,Icon("bin",Secondary,16),8,10);
        Place(archive,TextSlot(Ui("BaiCut 回收站"),169,36),34,0);
        Place(archive,Icon("arrow",Muted,13),264,11);
        Place(card,Key(archive,288,36,Ui("打开 BaiCut 回收站"),OpenBin),12,288+extra);
        return card;
    }

    private async Task ChooseFolderAsync()
    {
        if (_folderOpen) return;
        _folderOpen = true;
        try
        {
            var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.VideosLibrary };
            WinRT.Interop.InitializeWithWindow.Initialize(picker, _hwnd);
            picker.FileTypeFilter.Add("*");
            var picked = await picker.PickSingleFolderAsync();
            if (picked != null && !string.IsNullOrEmpty(picked.Path))
            {
                _settings.Folder = picked.Path;
                if (!_settings.Save()) { ShowError(Ui("本次保存位置已更新，设置未能写入磁盘。")); return; }
            }
            Render(false);
        }
        catch (Exception ex) { ShowError(UiF($"无法选择文件夹。{ex.Message}")); }
        finally { _folderOpen = false; }
    }

    private Canvas SourcesCard()
    {
        int height = Math.Min(5, Math.Max(1, _choices.Count)) * 53;
        var card = Row(358, 143 + height);
        TitleRow(card, _settings.Region ? Ui("选择显示器，再拖动框选") : _settings.Screen ? Ui("选择要录制的屏幕") : Ui("选择要录制的窗口"), Dismiss);
        if(!_settings.Screen)
            Place(card,Key(Label(Ui("手机投屏"),12,Accent,610),78,26,Ui("手机投屏"),PhoneEntrance,Wash,Well,8,false),222,16);
        var items = new StackPanel { Orientation = Orientation.Vertical, Spacing = 1 };
        if (_choices.Count == 0)
            items.Children.Add(TextSlot(_settings.Screen ? Ui("未检测到显示器") : Ui("请先打开或还原一个窗口"),
                328, 52, 13, Secondary, 500, HorizontalAlignment.Center));
        foreach (var item in _choices)
        {
            var face = Row(320, 52);
            var plate = Place(face, Box(34, 34, 9, Wash), 6, 9);
            plate.Child = Center(Icon(item.Display ? "monitor" : "window", Accent, 21), 34, 34);
            Place(face, TextSlot(item.Name, 242, 23, 13.5, TextInk, 600), 51, 5);
            Place(face, TextSlot(item.Subtitle, 240, 17, 11.5, Secondary, 450), 51, 28);
            Place(face, Icon("arrow", Muted, 14), 299, 19);
            items.Children.Add(Key(face, 326, 52, item.Name + (_settings.Region ? Ui(" · 框选区域") : Ui(" · 点击录制")), () => Choose(item)));
        }
        var scroller = new ScrollViewer
        {
            Content = items,
            Width = 338,
            Height = height,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        Place(card, scroller, 10, 53);
        Divider(card, 59 + height);
        string start = _settings.Region ? Ui("框选后确认") : _settings.Countdown > 0 ? UiF($"点击后 {_settings.Countdown} 秒开录") : Ui("点击即录");
        string audio = _microphone && SystemOn ? Ui("双声轨") :
            _microphone?Ui("麦克风"):SystemOn?_settings.OnlyAppAudio?Ui("所选应用"):Ui("全部系统声"):Ui("无声音");
        Place(card, TextSlot($"{start}  ·  {audio}" + (_camera ? Ui("  ·  摄像头") : ""), 257, 34, 11.5, Secondary, 500), 19, 67 + height);
        var link = Row(319, 30);
        Place(link, Icon("cursor", _settings.EditablePointer ? Accent : Secondary, 14), 0, 7);
        var label = _settings.EditablePointer ? UiF($"{PointerLabel}  ·  另存画面内的鼠标移动和点击") : PointerLabel;
        Place(link, TextSlot(label, 279, 30, 11.5, _settings.EditablePointer ? Accent : Secondary, 550), 20, 0);
        Place(link, Icon("arrow", Muted, 12), 302, 9);
        Place(card, Key(link, 319, 30, Ui("鼠标跟随 · ") + PointerLabel, TogglePointerSheet), 19, 101 + height);
        Place(card, Key(Label(Ui("刷新"), 12.5, Accent, 600), 54, 30, Ui("刷新列表"), ReloadSources, Wash, Well, 9, false),
            285, 69 + height);
        return card;
    }

    private TextBlock? _frameInfo,_gapInfo;
    private long _nextInfo;
    private void RefreshCaptureInfo()
    {
        if(_frameInfo==null || _gapInfo==null || Environment.TickCount64<_nextInfo)return;
        _nextInfo=Environment.TickCount64+750;
        var take=_session;
        _frameInfo.Text=UiF($"已写入 {take?.Written??0:N0} 帧  ·  丢弃 {take?.Dropped??0:N0} 帧");
        _gapInfo.Text=UiF($"最长源帧间隔 {take?.LongestSourceGapMs??0:0.0} ms  ·  包含静止时段");
    }

    private Canvas DetailsCard()
    {
        var card = Row(312, _qualityWarning?337:299);
        TitleRow(card, Ui("录制信息"), Dismiss);
        Place(card, TextSlot(_sourceName ?? "BaiCut", 274, 30, 13, TextInk, 600), 20, 51);
        Place(card, TextSlot($"{ResolutionLabel()}  ·  {_settings.Fps} fps  ·  {EncodingChoice.Label}" + (_camera ? Ui("  +  摄像头") : ""), 272, 24, 12, Secondary), 20, 80);
        Divider(card, 115);
        var take=_session;
        _frameInfo=Place(card,Label("",12,_qualityWarning?Danger:Secondary,550,276),20,208);
        _gapInfo=Place(card,Label("",11.5,Secondary,480,276),20,231);
        _nextInfo=0;
        RefreshCaptureInfo();
        Place(card,TextSlot(take?.GraphicsAdapter??Ui("正在连接显卡…"),276,24,11,Secondary,500),20,252);
        if(_qualityWarning)
        {
            var stat=_health.Current;
            Place(card,TextSlot(UiF($"最近 {stat.Interval/1000d:0.0} 秒丢弃 {stat.Dropped} 帧，建议降低画质"),278,26,12,Danger,520),20,287);
        }
        Place(card, TextSlot(Ui("暂停 / 继续"), 110, 32), 20, 126);
        Place(card, TextSlot(_pauseHotKey ?? Ui("用录制条操作"), 152, 32, 12.5, Secondary, 600,
            HorizontalAlignment.Right), 140, 126);
        Place(card, TextSlot(Ui("停止并保存"), 110, 32), 20, 160);
        Place(card, TextSlot(_stopHotKey ?? Ui("用录制条操作"), 152, 32, 12.5, Secondary, 600,
            HorizontalAlignment.Right), 140, 160);
        return card;
    }

    private string ResolutionLabel() => _settings.Resolution == 0 ? Ui("原始尺寸") : UiF($"{_settings.Resolution}p 上限");

    private Canvas ErrorCard()
    {
        var card = Row(328, 164);
        TitleRow(card, Ui("录制提示"), Dismiss);
        var label = Label(_message ?? Ui("请重新选择录制目标。"), 13, Secondary, 450, 288);
        label.TextWrapping = TextWrapping.Wrap;
        label.TextLineBounds = TextLineBounds.Full;
        label.MaxLines = 3;
        Place(card, label, 20, 54);
        Place(card, Key(Label(Ui("反馈问题"), 12, Accent, 580), 88, 33, Ui("反馈此次录制问题"), () =>
        {
            Dismiss();UpdateWindow.Feedback(this,Dark,UpdateBlock,new("record",new(){["stage"]="record"}));
        },Wash,Well,10),20,115);
        Place(card, Key(Label(Ui("知道了"), 13, Inverse, 600), 78, 33, Ui("知道了"), Dismiss, Accent, Accent, 10, false), 231, 115);
        return card;
    }

    private Canvas ToastCard(string text)
    {
        int width = Math.Clamp(40 + 13 * text.Length, 155, 354);
        var card = Row(width, 40);
        Place(card, Center(Label(text, 12.5, TextInk, 550), width - 20, 40), 10, 0);
        return card;
    }

    private Canvas Review()
    {
        var clip = _last!;
        bool warning = !string.IsNullOrEmpty(clip.Warning);
        int dy = warning ? 28 : 0;
        var card = Row(358, 350 + dy+(_archived!=null?38:0));
        TitleRow(card, Ui("录制已保存"), Reset);
        if(_metrics!=null)Place(card,Key(Label(Ui("录制报告"),12,Accent,580),80,26,Ui("查看录制报告"),ShowReport,Wash),222,15);
        var preview = new Grid { Width = 318, Height = 179, CornerRadius = new CornerRadius(10), Background = Ink(0x151B26) };
        var picture = new Image { Stretch = Stretch.Uniform };
        preview.Children.Add(picture);
        var play = Box(46, 46, 23, Ink(0x101522, 178));
        play.BorderBrush = Ink(0xFFFFFF, 85);
        play.BorderThickness = new Thickness(1);
        play.Child = Center(Icon("play", Ink(0xFFFFFF), 20), 44, 44);
        preview.Children.Add(play);
        var duration = Box(53, 22, 6, Ink(0x000000, 160));
        duration.HorizontalAlignment = HorizontalAlignment.Right;
        duration.VerticalAlignment = VerticalAlignment.Bottom;
        duration.Margin = new Thickness(8);
        duration.Child = Center(Label($"{(int)clip.Duration.TotalMinutes:00}:{clip.Duration.Seconds:00}", 11.5, Ink(0xFFFFFF), 600), 53, 22);
        preview.Children.Add(duration);
        bool pointer = File.Exists(Path.ChangeExtension(clip.Path, ".cursor.json"));
        Place(card, Key(preview, 318, 179, pointer ? Ui("打开鼠标跟随预览") : Ui("播放录制"), () => { if (pointer) OpenEditor(clip.Path); else OpenClip(clip.Path); }, Empty, Empty), 20, 54);
        _ = LoadThumbnail(clip, picture);
        Place(card, TextSlot(Path.GetFileName(clip.Path), 315, 25, 13.5, TextInk, 650), 21, 242);
        string hint = UiF($"{clip.Size.Width} × {clip.Size.Height}  ·  {clip.Duration.TotalSeconds:0.0} 秒  ·  {(clip.Audio ? Ui("有声音") : Ui("无声音"))}");
        if (pointer) hint += Ui("  ·  独立光标");
        Place(card, TextSlot(hint, 314, 19, 11.5, Secondary), 21, 268);
        if (warning) Place(card, TextSlot(clip.Warning!, 318, 26, 12, Danger, 550), 21, 289);
        if(_archived!=null)
        {
            string name=Ui("已存入「")+DestinationName(_archiveKey)+"」";
            Place(card,Key(TextSlot(name,177,31,12,Secondary),181,31,Ui("更改归属"),ChooseDestination),18,294+dy);
            Place(card,Key(Label(Ui("更改"),12,Accent,600),46,31,Ui("更改归属"),ChooseDestination),199,294+dy);
            Place(card,Key(Label(Ui("创作板"),12,Accent,600),83,31,Ui("打开创作板"),OpenRecordedBoard,Wash),255,294+dy);
            dy+=38;
        }
        Place(card, Key(Icon("folder", TextInk, 17), 39, 36, Ui("在文件夹中显示"), () => Reveal(clip.Path), Soft, Well), 20, 298 + dy);
        Place(card, Key(new FontIcon { Glyph = "\uE8C8", FontSize = 15, Foreground = TextInk },
            39, 36, Ui("复制视频到剪贴板"), () => _ = CopyClipAsync(clip.Path), Soft, Well), 65, 298 + dy);
        Place(card, Key(Label(Ui("再录一段"), 13, TextInk, 550), 88, 36, Ui("返回录制条"), Reset, Soft, Well, 10, false),
            110, 298 + dy);
        Place(card, Key(Label(Ui("开始剪辑"), 13, Inverse, 600), 134, 36, Ui("开始剪辑"), () => OpenEditor(clip.Path),
            Accent, Accent, 10, false), 204, 298 + dy);
        return card;
    }

    private static async Task LoadThumbnail(BaiCut.Media.Windows.RecordedClip recording, Image image)
    {
        try
        {
            var size = new CaptureSize(640, 360).Fit(recording.Size.Width, recording.Size.Height);
            var file = await StorageFile.GetFileFromPathAsync(recording.Path);
            var clip = await MediaClip.CreateFromFileAsync(file);
            var scene = new MediaComposition();
            scene.Clips.Add(clip);
            using var stream = await scene.GetThumbnailAsync(TimeSpan.FromMilliseconds(Math.Min(420, clip.OriginalDuration.TotalMilliseconds / 3)),
                size.Width, size.Height, VideoFramePrecision.NearestFrame);
            var bitmap = new BitmapImage();
            await bitmap.SetSourceAsync(stream);
            image.Source = bitmap;
            Program.Trace($"Thumbnail ready {bitmap.PixelWidth} x {bitmap.PixelHeight}");
        }
        catch (Exception error) { Program.Trace("Thumbnail: " + error); }
    }

    private void OpenRecordedBoard()
    {
        if(_last!=null)OpenEditor(_archiveKey!=""?BaiCut.Media.Windows.AppStorage.RestorePath(_archiveKey):_last.Path,board:true);
    }

    private async void OpenEditor(string? path, int studio = 0, string? phoneCamera=null,bool board=false)
    {
        if (Program.Inspect != null || _session != null || _launchingStudio) return;
        try
        {
            _launchingStudio=true;
            _inputRevision++;
            _sheet=Sheet.None;
            _toast=null;
            Render(false);
            await _preview.Stop().WaitAsync(TimeSpan.FromSeconds(5));
            if(_closing || _session!=null || _sheet!=Sheet.None)return;
            var args = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
            args.Environment[AppUpdates.ParentVariable] = Environment.ProcessId.ToString();
            args.ArgumentList.Add("--editor");
            if(studio>0)args.Environment[BoardStore.Launch]=_archiveKey;
            else args.Environment.Remove(BoardStore.Launch);
            if(board)args.Environment[BoardStore.Open]="1";
            if(studio>0)
            {
                args.ArgumentList.Add(studio==1?"--camera-studio":"--camera-device");
                args.Environment[StudioRequest.Variable]=new StudioRequest(phoneCamera==null && _microphone,studio==1 && (_studioMode==1?_studioMirror:_inputMirror),
                    studio==1 && _studioBeauty,TakeTitle.Clean(_takeTitle),phoneCamera==null?_audioEndpoint:null,phoneCamera??_videoEndpoint,phoneCamera!=null || StudioHd,CurrentCodec,phoneCamera!=null).Encode();
            }
            else if (path != null) args.ArgumentList.Add(path);
            _prompt?.Suspend();
            _script.Flush();
            using var editor = Process.Start(args) ?? throw new InvalidOperationException(Ui("启动进程失败。"));
            if (studio>0)
            {
                // Keep the busy indicator visible during a cold start without blocking WinUI.
                try { await Task.Run(()=>editor.WaitForInputIdle(1500)); }
                catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception)
                { /* A child that has already exited no longer has a message queue. */ }
            }
            _launchingStudio=false;
            if (_closing) return;
            _sheet = Sheet.None;
            _shadow.Hide();
            AppWindow.Hide();
            await editor.WaitForExitAsync();
            if(studio>0)_takeTitle="";
            if(!_closing)_script.Reload();
            if (!_closing && editor.ExitCode == AppUpdates.UpdatingExitCode && !AppWindow.IsVisible && UpdateBlock() == null)
            {
                Quit();
                return;
            }
            if (!_closing && _session == null)
            {
                AppWindow.Show();
                Activate();
                Render(false);
            }
        }
        catch (Exception ex)
        {
            _launchingStudio=false;
            if (_closing) return;
            AppWindow.Show();
            SyncPrompt();
            string target=studio switch {1=>Ui("口播设置"),2=>Ui("设备设置"),_=>Ui("剪辑台")};
            ShowError(Ui("无法打开")+target+"。" + ex.Message);
        }
        finally
        {
            if (_launchingStudio)
            {
                _launchingStudio=false;
                if (!_closing) Render(false);
            }
        }
    }

    private void OpenFolder()
    {
        try
        {
            Directory.CreateDirectory(_settings.Folder);
            Process.Start(new ProcessStartInfo(_settings.Folder) { UseShellExecute = true });
        }
        catch (Exception ex) { ShowError(UiF($"无法打开保存目录。{ex.Message}")); }
    }

    private void OpenClip(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) { ShowError(UiF($"无法打开成片。{ex.Message}")); }
    }

    private void Reveal(string path)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { "/select,", path }, UseShellExecute = false }); }
        catch (Exception ex) { ShowError(UiF($"无法定位文件。{ex.Message}")); }
    }

    private async Task CopyClipAsync(string path)
    {
        try
        {
            var data = new DataPackage();
            data.SetStorageItems(new[] { await StorageFile.GetFileFromPathAsync(path) });
            Clipboard.SetContent(data);
            Clipboard.Flush();
            Toast(Ui("视频文件已复制"));
        }
        catch (Exception) { ShowError(Ui("无法复制成片，请在文件夹中打开。")); }
    }
}

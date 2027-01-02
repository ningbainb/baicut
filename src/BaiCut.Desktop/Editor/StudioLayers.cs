using System.Text;
using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private sealed record LayerReference(string Path, LayerClip Layer);
    private readonly Dictionary<Guid, StudioTrack> _tracks = [];
    private Guid? _chosenLayer;
    private DeviceTake? _take;
    private long _takeAt;
    private bool _cancelStart, _takeBusy, _takeCamera, _lastMute, _lastLoop;
    private readonly List<UIElement> _takeLocked = [];
    private double _takeSpeed;
    private readonly Border _takeStatus = Tile(0xB5353C, 10);
    private readonly TextBlock _takeTimer = Copy("", 12, White, 620);
    private static readonly string[] Photos = [".png", ".jpg", ".jpeg", ".bmp", ".webp"];
    private static readonly string[] Sounds = [".wav", ".mp3", ".aac", ".m4a", ".wma", ".flac"];

    private void SetupTakeControls()
    {
        _takeStatus.Visibility = Visibility.Collapsed;
        _takeStatus.HorizontalAlignment = HorizontalAlignment.Center;
        _takeStatus.VerticalAlignment = VerticalAlignment.Top;
        _takeStatus.Margin = new Thickness(0, 13, 0, 0);
        _takeStatus.Padding = new Thickness(14, 5, 6, 5);
        var panel = Rail(8);
        panel.Children.Add(_takeTimer);
        panel.Children.Add(Word(Ui("停止"), Ui("停止并添加到工程"), () => _ = FinishTake(true), 64, fill: White));
        panel.Children.Add(Word(Ui("放弃"), Ui("放弃本次录制"), () => _ = FinishTake(false), 64, fill: White));
        _takeStatus.Child = panel;
        Put(_root, _takeStatus, 0, 1);
    }

    private async Task BeginTake(bool camera)
    {
        if (!Ready || _dialog || _take != null || _takeBusy || Program.Inspect != null) return;
        if (_opening || _player == null) { Notify(Ui("请等待预览就绪。")); return; }
        if (Edit.Duration - _position < 9000) { Notify(Ui("请先将播放头移到要开始录制的位置。")); return; }
        _takeBusy = true;
        _cancelStart = false;
        _dialog = true;
        PausePlayback();
        _takeAt = _position;
        _lastMute = _mute;
        _lastLoop = _loop;
        _takeCamera = camera;
        _takeStatus.Visibility = Visibility.Visible;
        _takeTimer.Text = camera ? Ui("正在打开摄像头…") : Ui("正在打开麦克风…");
        _takeSpeed = _speed;
        foreach (var item in _root.Children)
        {
            if (item != _takeStatus && item.IsHitTestVisible) { _takeLocked.Add(item); item.IsHitTestVisible = false; }
        }
        try
        {
            _take = new DeviceTake();
            await _take.Start(_folder, camera, true, () => _cancelStart,preferRate:camera&&RecorderSettings.Load().PreferCameraRate);
            if (_cancelStart)
            {
                _takeBusy = false;
                await FinishTake(false);
                return;
            }
            _mute = true;
            _loop = false;
            _player.IsLoopingEnabled = false;
            _speed = 1;
            _player.PlaybackRate = 1;
            UpdateSound();
            Play();
            _takeBusy = false;
        }
        catch (Exception ex)
        {
            _takeBusy = false;
            if (_take != null) await FinishTake(false);
            else
            {
                _dialog = false;
                _takeStatus.Visibility = Visibility.Collapsed;
                foreach (var item in _takeLocked) item.IsHitTestVisible = true;
                _takeLocked.Clear();
            }
            if (!_cancelStart) Notify(Ui("无法开始录制，请检查设备权限和保存位置。") + ex.Message);
        }
    }

    private async Task FinishTake(bool keep)
    {
        if (_takeBusy)
        {
            if (_take != null) _cancelStart = true;
            return;
        }
        if (_take == null) return;
        _takeBusy = true;
        PausePlayback();
        _takeTimer.Text = Ui("正在收尾…");
        var take = _take;
        _take = null;
        try
        {
            string? path = await take.Stop(keep);
            if (keep && path != null)
                await AddLayer(path, _takeCamera ? LayerType.Video : LayerType.Narration, _takeAt,portrait:_takeCamera);
        }
        catch (Exception ex) { Notify(Ui("录制未能加入工程。") + ex.Message); }
        finally
        {
            _takeBusy = false;
            _dialog = false;
            _takeStatus.Visibility = Visibility.Collapsed;
            foreach (var item in _takeLocked) item.IsHitTestVisible = true;
            _takeLocked.Clear();
            _speed = _takeSpeed;
            if (_player != null && !_opening) _player.PlaybackRate = _speed;
            _mute = _lastMute;
            _loop = _lastLoop;
            if (_player != null) _player.IsLoopingEnabled = _loop;
            UpdateSound();
        }
    }

    private async Task<string?> PickLocal(string[] extensions)
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.VideosLibrary };
        WinRT.Interop.InitializeWithWindow.Initialize(picker, _hwnd);
        foreach (string item in extensions) picker.FileTypeFilter.Add(item);
        return (await picker.PickSingleFileAsync())?.Path;
    }

    private async Task ImportTrack(bool audio)
    {
        if (!Ready || _dialog) return;
        _dialog = true;
        PausePlayback();
        try
        {
            var path = await PickLocal(audio ? Sounds : [.. Formats, .. Photos]);
            if (path == null) return;
            var kind = audio ? LayerType.Audio : Photos.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase) ? LayerType.Photo : LayerType.Video;
            await AddLayer(path, kind, Math.Min(_position, Edit.Duration - 1));
        }
        catch (Exception ex) { Notify(Ui("素材无法添加。") + ex.Message); }
        finally { _dialog = false; }
    }

    private async Task AddLayer(string path, LayerType kind, long start, long offset = 0,bool muted=false,bool portrait=false)
    {
        if (_session == null) return;
        if (Edit.Layers.Count >= 2048 || Edit.Layers.Select(x => x.MediaId).Distinct().Count() >= 120) throw new InvalidOperationException(Ui("图层已达 120 个。"));
        var asset = await StudioTrack.Load(path, kind);
        if (_closed) return;
        if (Edit.Duration - start < 3000) start = 0;
        long length = Math.Min(Edit.Duration - start, asset.Duration - offset);
        if (length < 1) throw new InvalidOperationException(Ui("图层没有有效时长。"));
        var id = Guid.NewGuid();
        var item = new LayerClip(id, kind, start, length, offset, muted ? 0 : kind == LayerType.Audio ? .38 : 1)
            {KeepTime=kind==LayerType.Audio&&start==0&&length==Edit.Duration};
        if(portrait)item=item with {Scale=29,Left=96,Top=47,Portrait=new()};
        _tracks.Add(id, asset);
        _session.SetLayer(item);
        _chosenLayer = id;
        _tab = Inspector.Layers;
        Changed(start);
    }

    private void LayerPanel(StackPanel panel)
    {
        Pair(panel, Ui("＋ 画中画"), Ui("＋ 本地音频"), () => _ = ImportTrack(false), () => _ = ImportTrack(true));
        Pair(panel, Ui("录旁白"), Ui("录摄像头"), () => _ = BeginTake(false), () => _ = BeginTake(true));
        var tip = Copy(Ui("从播放头开始。录旁白会启用麦克风，录摄像头会同时启用麦克风。"), 11.5, Sub);
        tip.TextWrapping = TextWrapping.Wrap;
        panel.Children.Add(tip);
        if (Edit.Layers.Count == 0) return;
        panel.Children.Add(Line());
        var item = Edit.Layers.FirstOrDefault(x => x.Id == _chosenLayer) ?? Edit.Layers.Last();
        if (item.Card != null) { _chosenLayer = item.Id; panel.Children.Add(Word(Ui("编辑动效"), Ui("修改或移除步骤卡"), () => SwitchTab(Inspector.Motion), 0, fill: Tint)); }
        var track = _tracks.GetValueOrDefault(item.MediaId);
        string Title(LayerClip layer) => layer.Kind switch { LayerType.Mic => Ui("麦克风"), LayerType.SystemSound => Ui("系统声"), LayerType.Photo => Ui("图片"), LayerType.Narration => Ui("旁白"), LayerType.Video => Ui("画中画"), LayerType.Motion => Ui("动效"), _ => Ui("音频") };
        var choose = new ComboBox
        {
            ItemsSource = Edit.Layers.Select((c, i) => $"{i + 1}   {Title(c)}  ·  {c.Card?.Title ?? Path.GetFileName(_tracks[c.MediaId].Source)}").ToArray(),
            SelectedIndex = Edit.Layers.IndexOf(item),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MaxWidth = 228
        };
        choose.SelectionChanged += (_, _) =>
        {
            if (choose.SelectedIndex < 0 || choose.SelectedIndex >= Edit.Layers.Count) return;
            _chosenLayer = Edit.Layers[choose.SelectedIndex].Id; DrawInspector();
        };
        panel.Children.Add(choose);
        if (track == null) return;
        void Commit(LayerClip layer)
        {
            if (!Ready || !Edit.Layers.Contains(item)) return;
            if (_session!.SetLayer(layer)) { _chosenLayer = layer.Id; Changed(Math.Min(layer.Start, Edit.Duration)); }
        }
        if(item.Kind==LayerType.Video)
        {
            RotationPanel(panel,item);
            panel.Children.Add(Copy(Ui("人像框"),13,Text,620));
            panel.Children.Add(PortraitChoices(item.Portrait?.Shape,shape=>{
                if(!Ready||!Edit.Layers.Contains(item)||item.Portrait?.Shape==shape)return;
                var current=item.Portrait??new PortraitStyle();
                var next=item with{Portrait=shape==null&&current.Background==PortraitBackground.Original
                    ?null:current with{Shape=shape??PortraitShape.Frameless}};
                if(_session!.SetLayer(next))Changed(_position);
            },true));
            panel.Children.Add(Copy(Ui("人像背景"),13,Text,620));
            panel.Children.Add(BackgroundPicker(item.Portrait?.Background??PortraitBackground.Original,mode=>{
                if(!Ready||!Edit.Layers.Contains(item))return;
                var style=item.Portrait??new PortraitStyle(PortraitShape.Frameless,DuringZoom:100);
                var next=mode==PortraitBackground.Original&&style.Shape==PortraitShape.Frameless
                    ?null:style with{Background=mode};
                if(_session!.SetLayer(item with{Portrait=next}))Changed(_position);
            }));
            panel.Children.Add(Word(UiF($"画中画取景    {item.Framing?.Zoom??100}%"),Ui("调整框内画面、圆角、描边与阴影"),()=>_=EditVideoFraming(item),0,fill:Tint));
            if(item.Portrait!=null)
            {
                CameraMoves(panel,item);
                if(item.Portrait.Background!=PortraitBackground.Original)
                    panel.Children.Add(Tip(Ui("AI 在本机处理，原始视频仍含背景。")));
                panel.Children.Add(Tip(UiF($"主画面放大时，人像缩放至 {item.Portrait.DuringZoom}%。双击人像可调整取景。")));
            }
            if(item.Framing!=null)panel.Children.Add(Word(Ui("恢复完整画面"),Ui("仅恢复框内画面"),()=>Commit(item with {Framing=null}),0,fill:Well));
        }
        panel.Children.Add(Copy($"{Stamp(item.Start, true)}  –  {Stamp(item.Start + item.Length, true)}", 12, Sub));
        Pair(panel, Ui("定位开头"), Ui("移到播放头"), () => { Seek(item.Start); FollowCursor(true); }, () =>
        {
            if (Edit.Duration - _position < 3000) { Notify(Ui("播放头已到末尾。")); return; }
            Commit(item with { Start = _position, Length = Math.Min(Edit.Duration - _position, item.Length) });
        });
        Pair(panel, Ui("从此开始"), Ui("到此结束"), () =>
        {
            if (_position < item.Start || _position >= item.Start + item.Length - 3000) { Notify(Ui("请在图层时间范围内定位。")); return; }
            long delta = _position - item.Start;
            Commit(item with { Start = _position, Length = item.Length - delta, Offset = item.Offset + delta });
        }, () =>
        {
            long duration = Math.Min(_position - item.Start, track.Duration - item.Offset);
            if (duration < 3000) { Notify(Ui("请把播放头放在图层开始之后。")); return; }
            Commit(item with { Length = duration });
        });
        if(item.Kind==LayerType.Video || item.AudioOnly)
            panel.Children.Add(Word(item.AudioOnly?Ui("音轨同步…"):Ui("机位同步…"),Ui("按声音对齐或手动微调时间差"),()=>_=SyncDialog(item,_position),0,"\uE895",height:32,fill:Tint));
        if (!item.AudioOnly)
        {
            if(item.Kind==LayerType.Photo)LayerAnimationControls(panel,item,Commit);

            panel.Children.Add(Copy(Ui("画面大小"), 12, Text, 600));
            Adjust(panel, 5, 100, item.Scale, "%", v => Commit(item with { Scale = v }));
            panel.Children.Add(Copy(Ui("画中画位置"), 12, Text, 600));
            var group = Matrix([-1, -1, -1], [28, 28, 28]);
            int[] points = item.Portrait==null?[6,50,94]:[0,50,100];
            for (int n = 0; n < 9; n++)
            {
                int x = points[n % 3], y = points[n / 3];
                bool active = item.Left == x && item.Top == y;
                var dot = Tile(active ? AccentBlue : Sub, 2); dot.Height = 8; dot.Width = 12;
                Put(group, ActionKey(dot, Ui("调整画中画位置 ") + (n + 1), () => Commit(item with { Left = x, Top = y }), 68, 24, active ? Tint : Paper, 6), n % 3, n / 3);
            }
            panel.Children.Add(group);
            panel.Children.Add(Copy(Ui("不透明度"), 12, Text, 600));
            Adjust(panel, 0, 100, item.Opacity, "%", v => Commit(item with { Opacity = v }));
        }
        if(item.CanKeepTime)AudioTiming(panel,item);
        if (track.HasAudio)
        {
            panel.Children.Add(Copy(Ui("图层音量"), 12, Text, 600));
            Adjust(panel, 0, 100, (int)Math.Round(item.Volume * 100), "%", v => Commit(item with { Volume = v / 100d }));
        }
        panel.Children.Add(Word(Ui("移除图层"), Ui("从工程中移除，不删除原文件"), () =>
        {
            if (_session!.RemoveLayer(item.Id)) { _chosenLayer = null; Changed(_position); }
        }, 0, "\uE74D", false, 32, Paper));
    }

    private async Task SplitSound(VideoAsset source)
    {
        if (!Ready || _dialog) return;
        _dialog = true;
        PausePlayback();
        var session = _session!;
        var clip = session.Selection;
        try
        {
            var mic = await StudioTrack.Load(Path.ChangeExtension(source.Path, ".mic.m4a"), LayerType.Mic);
            var desktop = await StudioTrack.Load(Path.ChangeExtension(source.Path, ".system.m4a"), LayerType.SystemSound);
            if (Math.Abs(mic.Duration - source.Duration) > 9000 || Math.Abs(desktop.Duration - source.Duration) > 9000)
                throw new InvalidDataException(Ui("分轨时长与录屏不一致。"));
            var mid = Guid.NewGuid();
            var sid = Guid.NewGuid();
            if (_closed || session != _session || session.Selection != clip) return;
            if (!session.SetStems(mid, sid)) { Notify(Ui("当前范围已有独立音轨，或音轨数已达上限。")); return; }
            _tracks[mid] = mic;
            _tracks[sid] = desktop;
            _chosenLayer = mid;
            Changed(_position);
            Notify(Ui("已静音选中片段的原混音，可单独调整两路音量。"));
        }
        catch (Exception ex) { Notify(Ui("声音分轨无法加载。") + ex.Message); }
        finally { _dialog = false; }
    }

    private void AudioTiming(StackPanel panel,LayerClip item)
    {
        var owner=_session;
        var choice=SelectBox(Ui("移动画面时"),[Ui("随片段移动"),Ui("保持时间位置")],item.KeepTime?1:0);
        ToolTipService.SetToolTip(choice,Ui("全片配乐可保持连续，旁白和音效可跟随镜头。"));
        choice.SelectionChanged+=(_,_)=>{
            if(owner==null||_session!=owner||choice.SelectedIndex<0||!Edit.Layers.Contains(item))return;
            if(owner.SetLayer(item with{KeepTime=choice.SelectedIndex==1}))Changed(_position);
        };
        panel.Children.Add(choice);
    }

    private void AudioLayers(StackPanel panel, VideoAsset source)
    {
        var session = _session!;
        long start = Edit.At(session.Selected), end = start + session.Selection.Length;
        var tracks = Edit.Layers.Where(x => x.Start < end && x.Start + x.Length > start && x.Card == null && _tracks[x.MediaId].HasAudio).ToArray();
        if (!tracks.Any(x => x.Kind is LayerType.Mic or LayerType.SystemSound) &&
            File.Exists(Path.ChangeExtension(source.Path, ".mic.m4a")) && File.Exists(Path.ChangeExtension(source.Path, ".system.m4a")))
            panel.Children.Add(Word(Ui("拆分麦克风和系统声音"), Ui("将当前片段切换为两路可编辑音轨"), () => _ = SplitSound(source), 0, fill: Tint));
        foreach (var layer in tracks.Take(16))
        {
            string name = layer.Kind switch
            {
                LayerType.Mic => Ui("麦克风"),
                LayerType.SystemSound => Ui("系统声音"),
                LayerType.Narration => Ui("旁白"),
                _ => Path.GetFileName(_tracks[layer.MediaId].Source)
            };
            var header = Matrix([-1, 32]);
            Put(header, Copy(name, 12.5, Text, 580));
            Put(header, Tool("\uE70F", Ui("编辑音轨"), () => { _chosenLayer = layer.Id; SwitchTab(Inspector.Layers); }, 12, 25), 1);
            panel.Children.Add(header);
            if(layer.CanKeepTime)AudioTiming(panel,layer);
            Adjust(panel, 0, 100, (int)Math.Round(layer.Volume * 100), "%", v =>
            {
                if (Ready && _session == session && Edit.Layers.Contains(layer) && session.SetLayer(layer with { Volume = v / 100d }))
                    Changed(_position);
            });
        }
    }

    private async Task ImportSrt(string? supplied = null)
    {
        if (!Ready || _dialog) return;
        _dialog = true;
        PausePlayback();
        try
        {
            var file = supplied ?? await PickLocal([".srt"]);
            if (file == null) return;
            if (new FileInfo(file).Length > 3 * 1024 * 1024) throw new InvalidDataException(Ui("请选择小于 3 MB 的 UTF-8 字幕。"));
            var cues = Subtitles.Parse(await File.ReadAllTextAsync(file, new UTF8Encoding(false, true)));
            var active = cues.Where(c => c.Start < Edit.Duration).Select(c => CaptionCue.FromSrt(c with { End = Math.Min(c.End, Edit.Duration) })).ToArray();
            if (active.Length == 0) { Notify(Ui("字幕不在视频时间范围内。")); return; }
            _session!.SetDialogue(new(active, Edit.Dialogue.Style));
            _tab = Inspector.Captions;
            _shelf = Inspector.Captions;
            _cueId = active[0].Id;
            _session.Select(Edit.Find(cues[0].Start));
            Changed(cues[0].Start);
            Notify(UiF($"已导入字幕，可按 Ctrl+Z 整体撤销。"));
        }
        catch (Exception ex) { Notify(Ui("字幕导入失败。") + ex.Message); }
        finally { _dialog = false; }
    }

    private async Task ExportSrt()
    {
        if (!Ready || _dialog) return;
        _dialog = true;
        try
        {
            string text = Subtitles.Encode(Edit);
            if (string.IsNullOrWhiteSpace(text)) { Notify(Ui("还没有字幕。")); return; }
            var picker = new FileSavePicker { SuggestedFileName = SafeName(_name), SuggestedStartLocation = PickerLocationId.VideosLibrary };
            WinRT.Interop.InitializeWithWindow.Initialize(picker, _hwnd);
            picker.FileTypeChoices.Add(Ui("SRT 字幕"), new List<string> { ".srt" });
            if (await picker.PickSaveFileAsync() is { } file && file.FileType.Equals(".srt", StringComparison.OrdinalIgnoreCase))
            {
                await File.WriteAllTextAsync(file.Path, text, new UTF8Encoding(true));
                Notify(Ui("已导出 UTF-8 字幕。"));
            }
        }
        catch (Exception ex) { Notify(ex.Message); }
        finally { _dialog = false; }
    }
}

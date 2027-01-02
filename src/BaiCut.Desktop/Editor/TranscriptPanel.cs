using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private readonly Grid _transcript = Matrix(rows: [0, 0, 0, -1, 0]);
    private readonly TextBox _query = InlineText("", Ui("查找字幕"));
    private readonly ListView _lines = new() { SelectionMode = ListViewSelectionMode.Single, FontSize = 12 };
    private readonly Border _voiceInfo = Tile(Tint, 8);
    private CaptionTrack? _indexed;
    private int[] _lineIndices = [];
    private readonly Dictionary<Guid, int> _lineLookup = [];
    private bool _syncLines;

    private void BuildTranscript()
    {
        _dialogueView.Child = _cuePicture;
        var buttons = Put(_transcript, Matrix([-1, 6, 27]));
        buttons.Margin = new Thickness(10, 10, 10, 4);
        Put(buttons, Labeled("plus", Ui("在播放头添加"), Ui("在播放头添加字幕"), InsertDialogue, 0, 26, Text, Well, 13, 11.5));
        Button menu = null!;
        menu = Put(buttons, Glyph("\uE712", Ui("字幕选项"), () => Menu(menu, CaptionMenu()), 13, 26, Text, Well), 2);
        var style = Matrix([-1, 0]); style.Margin=new Thickness(2,0,0,0);
        Put(style, Copy(Ui("全部字幕的样式"), 12.5, Text, 650));
        Put(style, Mark("right", 13, Sub), 1);
        var editStyle=Put(_transcript,ActionKey(style,Ui("编辑全部字幕的样式"),()=>{_allStyles=true;SwitchTab(Inspector.Captions);},0,36),0,1);
        editStyle.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        editStyle.Margin=new Thickness(10,4,10,7);
        Put(_transcript, _query, 0, 2).Margin = new Thickness(10, 0, 10, 6);
        _query.Visibility = Visibility.Collapsed;
        Put(_transcript, _lines, 0, 3).Margin = new Thickness(8, 0, 8, 0);
        // Keep the ListView virtualized. The time column is measured once per
        // visible container and never depends on the digits or cue content.
        _lines.ItemTemplate = (DataTemplate)Microsoft.UI.Xaml.Markup.XamlReader.Load("""
          <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
             <Grid ColumnSpacing="6" VerticalAlignment="Center">
               <Grid.ColumnDefinitions><ColumnDefinition Width="Auto"/><ColumnDefinition Width="*"/></Grid.ColumnDefinitions>
               <TextBlock FontSize="11.5" Width="56" Typography.NumeralAlignment="Tabular" VerticalAlignment="Center" IsTextScaleFactorEnabled="False"/>
               <TextBlock Grid.Column="1" Text="{Binding}" FontSize="12.5" VerticalAlignment="Center"
                   TextTrimming="CharacterEllipsis" TextWrapping="NoWrap" IsTextScaleFactorEnabled="False"/>
             </Grid>
          </DataTemplate>
          """);
        _lines.ItemContainerStyle = (Style)Microsoft.UI.Xaml.Markup.XamlReader.Load("""
          <Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="ListViewItem">
             <Setter Property="MinHeight" Value="0"/><Setter Property="Height" Value="34"/>
             <Setter Property="HorizontalContentAlignment" Value="Stretch"/>
             <Setter Property="Padding" Value="8,0"/><Setter Property="CornerRadius" Value="7"/>
          </Style>
          """);
        _lines.ContainerContentChanging+=PrepareCueRow;
        _voiceInfo.Margin = new Thickness(10, 4, 10, 9); Put(_transcript, _voiceInfo, 0, 4);
        _query.TextChanged += (_, _) => { _indexed = null; RefreshTranscript(); };
        _lines.SelectionChanged += (_, _) =>
        {
            int selected = _lines.SelectedIndex;
            if (_syncLines || !Ready || selected < 0 || selected >= _lineIndices.Length) return;
            int index = _lineIndices[selected];
            if (index < Edit.Dialogue.Cues.Count) SelectCue(Edit.Dialogue.Cues[index]);
        };
    }

    private IEnumerable<(string Label, Action Action)> CaptionMenu()
    {
        yield return (Ui("自动识别字幕…"), () => _ = Recognize());
        yield return (Ui("按语音校准字幕"), () => _ = AlignVoice());
        yield return (Ui("生成英文第二语言"), () => _ = TranslateAll(Ui("英语")));
        yield return (Ui("翻译为简体中文"), () => _ = TranslateAll(Ui("简体中文")));
        yield return (Ui("查找字幕"), () =>
        {
            _query.Visibility = _query.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            if (_query.Visibility == Visibility.Visible) _query.Focus(FocusState.Programmatic); else _query.Text = "";
        }
        );
        yield return (Ui("导入 SRT"), () => _ = ImportSrt());
        yield return (Ui("导出 SRT"), () => _ = ExportSrt());
        yield return (Ui("智能去停顿和重录"), () => _ = SmartCut());
        yield return (Ui("识别偏好…"), () => _ = EditorPreferences());
    }

    private void PrepareCueRow(ListViewBase sender,ContainerContentChangingEventArgs args)
    {
        if(args.InRecycleQueue||_indexed==null||(uint)args.ItemIndex>=(uint)_lineIndices.Length)return;
        if(args.ItemContainer.ContentTemplateRoot is not Grid row)
        {
            if(args.Phase==0)args.RegisterUpdateCallback(PrepareCueRow);
            return;
        }
        var lines=_indexed.Cues;
        var cue=lines[_lineIndices[args.ItemIndex]];
        var stamp=(TextBlock)row.Children[0];
        stamp.Width=lines[^1].End>=3600L*90000?76:56;
        stamp.Text=Stamp(cue.Start,true);
        stamp.FontFamily=StudioFont;stamp.Foreground=ColorOf(Sub);
        var words=(TextBlock)row.Children[1];
        words.FontFamily=StudioFont;words.Foreground=ColorOf(Text);
        AutomationProperties.SetName(args.ItemContainer,stamp.Text+" "+args.Item);
    }

    private void RefreshTranscript()
    {
        if (_shelf != Inspector.Captions || _session == null) return;
        if (_indexed != Edit.Dialogue)
        {
            _syncLines = true;
            try
            {
                _lineLookup.Clear();
                string query = _query.Text.Trim();
                var cues = Edit.Dialogue.Cues;
                _lineIndices = Enumerable.Range(0, cues.Count).Where(i => query.Length == 0 ||
                    cues[i].Lines(true).Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
                var text = new string[_lineIndices.Length];
                for (int i = 0; i < text.Length; i++)
                {
                    var c = cues[_lineIndices[i]];
                    _lineLookup[c.Id] = i;
                    string badge = c.Confidence is < 0.65 ? "? " : "";
                    text[i] = badge + c.Text.Replace('\n', ' ');
                }
                _indexed = Edit.Dialogue; _lines.ItemsSource = text;
            }
            finally { _syncLines = false; }
        }
        if (CurrentCue is { } active) SyncLine(active.Id);
        UpdateVoiceBox();
    }

    private void SyncLine(Guid id)
    {
        if (!_lineLookup.TryGetValue(id, out int index) || _lines.SelectedIndex == index || index >= _lines.Items.Count) return;
        _syncLines = true;
        try
        {
            _lines.SelectedIndex = index;
            if (_lines.SelectedItem != null) _lines.ScrollIntoView(_lines.SelectedItem);
        }
        finally { _syncLines = false; }
    }

    private void UpdateVoiceBox()
    {
        if (_voiceInfo.Child is StackPanel previous) previous.Children.Clear();
        _voiceInfo.Child = null;
        if (_voiceStop != null)
        {
            var group = Rail(5, true); group.Padding = new Thickness(8);
            group.Children.Add(_voiceText); group.Children.Add(_voiceProgress);
            group.Children.Add(Word(Ui("停止识别"), Ui("停止本机识别"), () => _voiceStop?.Cancel(), 0, fill: Paper));
            _voiceInfo.Child = group;
            return;
        }
        var controls = Matrix([-1, 4, 30]);
        if (!SpeechReader.Available)
            Put(controls, Labeled("\uE896", Ui("获取语音模型 · 181 MB"), Ui("按需下载或导入本地 Whisper 语音模型"), () => _ = EnsureSpeechModelAsync(), 0, 29, Blue, Tint, 14, 11.2));
        else
            Put(controls, Labeled("\uE720", _session != null && Edit.Dialogue.Cues.Count > 0 ? Ui("重新识别") : Ui("自动识别字幕"),
                Ui("自动识别字幕"), () => _ = Recognize(), 0, 29, Blue, Tint, 14, 11.5));
        Put(controls, Glyph("sliders", Ui("识别语言与精度"), () => _ = EditorPreferences(), 14, 28, Blue, Tint), 2);
        _voiceInfo.Child = controls;
    }

    private void RefreshShelf()
    {
        if(_shelf!=Inspector.ClipList||!Ready)_clipBrowser=null;
        if(_shelf==Inspector.ClipList&&!Ready)_shelf=null;
        if (_shelf is Inspector.Titles or Inspector.Soundtrack && Ready &&
            _indexedSide==_shelf && ReferenceEquals(_shelfEdit,Edit) && _refreshShelfRows!=null)
        {
            _refreshShelfRows();
            return;
        }
        _shelfEdit=null; _refreshShelfRows=null; _indexedSide=null;
        if (_shelf is not { } shelf) { _binBody.Children.Clear(); return; }
        if(shelf==Inspector.ClipList)
        {
            _binTitle.Text=Ui("片段列表");
            (_clipBrowser??=new ClipBrowser(this)).Sync();
            return;
        }
        _binTitle.Text = Pages.First(t => t.Page == shelf).Label;
        if (shelf == Inspector.Library) { _binBody.Children.Clear(); MediaShelf(); return; }
        if (shelf == Inspector.Captions)
        {
            if (!_binBody.Children.Contains(_transcript)) { _binBody.Children.Clear(); _binBody.Children.Add(_transcript); }
            RefreshTranscript(); return;
        }
        if (shelf == Inspector.Assistant)
        {
            if (!_binBody.Children.Contains(_chatPanel)) { _binBody.Children.Clear(); _binBody.Children.Add(_chatPanel); }
            RefreshChat(); return;
        }
        _binBody.Children.Clear();
        var column = Rail(9, true); column.Margin = new Thickness(11, 12, 11, 14);
        var scroll = new ScrollViewer
        {
            Content = column,
            HorizontalScrollMode = ScrollMode.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        _binBody.Children.Add(scroll);
        if (shelf == Inspector.Titles)
        {
            Pair(column,Ui("动态标题"),Ui("贴图"),()=>OpenStudio(),()=>OpenStudio(1));
            Pair(column,Ui("标题工坊"),Ui("我的模板"),()=>_=Workshop(null,null),()=>OpenStudio(2));
            column.Children.Add(Labeled("sparkle", Ui("添加文字动效"), Ui("使用步骤卡"), () => AddCard(Templates[0]), 0, 30, Blue, Tint));
            column.Children.Add(Labeled("plus", Ui("添加标题"), Ui("从播放头开始添加两秒标题"), () => AddTitle(Ui("新标题")), 0, 29, Text, Well));
            var titles=Matrix([-1,7,-1],[54,7,54]);
            for(int i=0;i<TitleSamples.Length;i++)
            {
                var (label,sample,face)=TitleSamples[i];
                var look=CaptionRenderer.Typeface(face);
                var preview=Copy(sample,18,Text,look.Weight);
                preview.CharacterSpacing=look.Tracking;
                preview.FontFamily=new FontFamily(look.Family+", Microsoft YaHei UI");
                var fitted=new Viewbox{Child=preview,Stretch=Stretch.Uniform,MaxHeight=24,
                    MaxWidth=110,Margin=new Thickness(6,0,6,0)};
                var button=Put(titles,ActionKey(fitted,Ui("点按添加")+label+Ui("标题，或拖到时间线"),
                    ()=>AddTitle(sample,face),0,54,Well),i%2*2,i/2*2);
                button.CanDrag=true;
                button.DragStarting+=(_,e)=>
                {
                    _dragTitle=(sample,face);
                    e.AllowedOperations=Windows.ApplicationModel.DataTransfer.DataPackageOperation.Copy;
                    e.Data.SetText(sample);
                };
                button.DropCompleted+=(_,_)=>_dragTitle=null;
            }
            column.Children.Add(titles);
            column.Children.Add(Labeled("plus",Ui("添加贴图"),Ui("选择图片或视频"),()=>_ = ImportTrack(false),0,30,Text,Well));
            column.Children.Add(Labeled("\uE7B3",Ui("柔化或突出"),Ui("编辑局部效果"),()=>
            {
                if(!Ready){Notify(Ui("请先添加主画面。"));return;}
                _maskMode=true; _editSpatial=false; SwitchTab(Inspector.Effects);
            },0,30,Text,Well));
        }
        else
        {
            column.Children.Add(Labeled("plus", Ui("添加本地配乐"), Ui("添加音频"), () => _ = ImportTrack(true), 0, 30, Text, Well));
            column.Children.Add(Labeled("\uE720", Ui("录制旁白"), Ui("录制旁白，启用麦克风"), () => _ = BeginTake(false), 0, 30, Text, Well));
            column.Children.Add(Tip(Ui("从播放头位置加入素材，可裁剪、移位和单独调音。")));
        }
        if(Ready) BuildShelfRows(scroll,column,shelf);
    }

    private static (string Name,string Sample,TitleFace Face)[] TitleSamples => UiOptions<(string Name,string Sample,TitleFace Face)[]>(static () => [
        (Ui("醒目"),"STUDIO",TitleFace.Bold),(Ui("疏排"),Ui("片名"),TitleFace.Spaced),
        (Ui("章节"),Ui("01  /  开场"),TitleFace.Chapter),(Ui("衬线"),Ui("尾声"),TitleFace.Serif)]);
    private (string Text,TitleFace Face)? _dragTitle;

    private void AddTitle(string title,TitleFace face=TitleFace.Bold,long? at=null)
    {
        if (!Ready) { Notify(Ui("请先添加主画面。")); return; }
        if(_clipLocked){Notify(Ui("请先解锁画面轨。"));return;}
        PausePlayback();
        long start=Math.Clamp(at??_position,0,Edit.Duration-1);
        if (_session!.TitleRange(start, Math.Min(Edit.Duration,start+180000),title,face))
        {
            _session.Select(Edit.Find(start)); _tab = Inspector.Titles; Changed(start);
        }
    }
}

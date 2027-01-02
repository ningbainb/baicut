using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    // This UI is a sibling of MediaPlayerElement. The capture and mirror
    // passes have no reference to this card, its text or the recognizer.
    internal sealed class CameraPrompt
    {
        private readonly PrompterStore _store;
        private readonly Grid _host,_edit;
        private readonly Border _card;
        private readonly StackPanel _lines=Rail(0,true);
        private readonly TextBlock _continuous;
        private readonly ScrollViewer _scroll;
        private readonly PrompterScroll _clock;
        private readonly TextBlock _status=Copy("",11,White);
        private readonly TranslateTransform _move=new();
        private readonly TextBox _editor;
        private readonly Button _pause,_toggle,_up,_down,_read;
        private readonly Button[] _rows=new Button[3];
        private readonly Grid _footer;
        private readonly TextBlock[] _glyphs=new TextBlock[3];
        private readonly double _stageWidth;
        private double _height,_font;
        private int _columns;
        private PrompterScript _script;
        private bool _voice,_timed,_recordingPaused,_resumeClock;
        private string? _notice;
        private volatile bool _paused,_ended,_listening;
        private int _epoch;
        private readonly CancellationTokenSource _stop=new();
        private Task? _listener;
        internal Task Released=>_listener??Task.CompletedTask;
        private bool Editing=>_edit.Visibility==Visibility.Visible;
        internal bool Showing=>_host.Visibility==Visibility.Visible;
        private double TravelX=>Math.Max(0,_host.ActualWidth-_card.ActualWidth-16);
        private double TravelY=>Math.Max(0,_host.ActualHeight-_card.ActualHeight-16);
        internal PrompterScript.Position Bookmark=>_script.Bookmark;
        internal event Action<bool>? VisibilityChanged;
        private int Current=>_timed?(int)Math.Round(_scroll.VerticalOffset/_height):_script.Index;

        internal CameraPrompt(Grid preview,StackPanel controls,PrompterStore store,bool voice,
            bool setup=false,bool visible=true,PrompterScript.Position? start=null,double width=396)
        {
            _store=store;_voice=voice;_stageWidth=width;
            var doc=store.Draft;
            double cardWidth=Math.Min(Math.Clamp(width*.52,290,544),Math.Max(1,width-16));
            _font=ReadingFont(doc.Font,doc.Lines);
            _columns=Math.Clamp((int)Math.Floor((cardWidth-38)/_font),5,20);
            // WinUI counts one UTF-16 unit per hard return in SelectionStart.
            // Prepare the cue table in the same space before the first edit.
            _script=new(doc.Text.ReplaceLineEndings("\r"),_columns);
            if(start.HasValue)_script.Restore(start.Value);
            _height=Math.Ceiling(_font*1.32);
            _host=Put(preview,new Grid(),0,1);
            var stack=Rail(0,true);
            _card=Put(_host,new Border
            {
                Child=stack,Width=cardWidth,Padding=new Thickness(17,0,17,9),CornerRadius=new CornerRadius(12),
                VerticalAlignment=VerticalAlignment.Top,HorizontalAlignment=HorizontalAlignment.Left,
                Margin=new Thickness(8),RenderTransform=_move,BorderThickness=new(1),
                BorderBrush=ColorOf(White,38),Background=ColorOf(0x000000,(byte)Math.Round(204*doc.Opacity))
            });
            var bar=Matrix([26,26,-1,26],[26]);
            stack.Children.Add(bar);
            Button ButtonAt(int col,string icon,string label,Action click)=>
                Put(bar,ActionKey(Symbol(icon,12,White),label,click,24,24,0x292A2C),col);
            _up=ButtonAt(0,"\uE70E",Ui("上一行"),()=>Step(-1));
            _down=ButtonAt(1,"\uE70D",Ui("下一行"),()=>Step(1));
            ButtonAt(3,"\uE70F",Ui("编辑稿件"),Edit);
            var grip=Put(bar,new Grid{Background=ColorOf(0,0)},2);
            grip.Children.Add(new Border{Background=ColorOf(White,95),Width=26,Height=3,CornerRadius=new(2),Margin=new(0,0,26,0)});
            AttachDrag(grip);
            _card.PointerEntered+=(_,_)=>{_hoverCard=true;Update();};
            _card.PointerExited+=(_,_)=>{_hoverCard=false;Update();};
            _host.SizeChanged+=(_,_)=>Position();
            _card.SizeChanged+=(_,_)=>Position();
            _continuous=Copy("",_font,White,540);
            _continuous.LineHeight=_height;
            _continuous.LineStackingStrategy=LineStackingStrategy.BlockLineHeight;
            _continuous.VerticalAlignment=VerticalAlignment.Top;
            _continuous.TextTrimming=TextTrimming.None;
            _scroll=new ScrollViewer{Content=_continuous,VerticalScrollBarVisibility=ScrollBarVisibility.Hidden,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
            _clock=new(_scroll,_store);
            _clock.Attach();
            stack.Children.Add(_scroll);
            stack.Children.Add(_lines);
            _lines.Background=ColorOf(0,0);
            AttachDrag(_lines);
            for(int i=0;i<3;i++)
            {
                var text=Copy("",_font,White,560);
                text.Height=_height;text.LineHeight=_height;
                text.LineStackingStrategy=LineStackingStrategy.BlockLineHeight;
                text.TextTrimming=TextTrimming.None;
                _glyphs[i]=text;
                // Glyph width can differ from the estimate (fallback fonts,
                // English capitals, emoji). Never hide the end of a spoken cue.
                _lines.Children.Add(new Viewbox{Child=text,Height=_height,Stretch=Stretch.Uniform,
                    HorizontalAlignment=HorizontalAlignment.Left});
            }
            _status.Height=19;_status.Opacity=.82;
            stack.Children.Add(_status);

            _edit=Put(_host,Matrix([-1],[31,-1,34,35]));
            _edit.Visibility=Visibility.Collapsed;
            _edit.Background=ColorOf(Paper);_edit.CornerRadius=new(12);
            _edit.Padding=new(12,4,12,7);
            Put(_edit,Copy(Ui("编辑稿件"),16,Text,630));
            _editor=Put(_edit,new TextBox{AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,MaxLength=PrompterDraft.TextLimit,
                FontSize=17,PlaceholderText=Ui("写下或粘贴要讲的内容…"),IsSpellCheckEnabled=false,
                IsTextPredictionEnabled=false,VerticalContentAlignment=VerticalAlignment.Top},0,1);
            AutomationProperties.SetName(_editor,Ui("编辑口播稿"));
            _editor.PreviewKeyDown+=(_,e)=>
            {
                if(e.Key==Windows.System.VirtualKey.Enter && Microsoft.UI.Input.InputKeyboardSource
                    .GetKeyStateForCurrentThread(Windows.System.VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down))
                {e.Handled=true;FinishEdit(false);}
            };
            var settings=Put(_edit,Matrix([29,62,32,32,32,-1]),0,2);
            var menu=Put(settings,Tool("\uE713",Ui("提词设置"),()=>{},14,27));
            var options=InterfaceMotion.Menu();
            var warn=new ToggleMenuFlyoutItem{Text=Ui("偏离稿件时提示"),IsChecked=doc.WarnOffScript};
            warn.Click+=(_,_)=>_store.Change(_store.Draft with {WarnOffScript=warn.IsChecked});
            options.Items.Add(warn);
            void Choices<T>(string title,IEnumerable<T> values,T current,Func<T,string> label,Action<T> change)
            {
                var group=new MenuFlyoutSubItem{Text=title};
                foreach(var value in values)
                {
                    var item=new ToggleMenuFlyoutItem{Text=label(value),IsChecked=Equals(value,current)};
                    item.Click+=(_,_) =>
                    {
                        foreach(var choice in group.Items.OfType<ToggleMenuFlyoutItem>())choice.IsChecked=choice==item;
                        change(value);
                    };
                    group.Items.Add(item);
                }
                options.Items.Add(group);
            }
            Choices(Ui("提词字号"),Enumerable.Range(8,13).Select(i=>2*i),doc.Font,v=>v.ToString(),v=>
            {
                _store.Change(_store.Draft with {Font=v});
                SetRows(_store.Draft.Lines);
            });
            Choices(Ui("定速滚动速度"),PrompterDraft.Rates,doc.Speed,v=>$"{v:0.##}×",
                v=>_store.Change(_store.Draft with {Speed=v}));
            menu.Flyout=options;
            Put(settings,Copy(Ui("显示行数"),12,Text,550),1);
            for(int i=0;i<3;i++)
            {
                int n=i+1;
                _rows[i]=Put(settings,Word(n.ToString(),Ui("显示 ")+n+Ui(" 行"),()=>SetRows(n),30,height:25),2+i);
            }
            var actions=Put(_edit,Matrix([-1,105,8,72]),0,3);
            _read=Put(actions,Word(Ui("从光标处读"),Ui("从光标处读"),()=>FinishEdit(true),0,fill:Well),1);
            Put(actions,Word(Ui("完成"),Ui("完成编辑，保留当前位置"),()=>FinishEdit(false),0,primary:true),3);
            _editor.TextChanged+=(_,_)=>{
                if(!Editing || _ended)return;
                _store.Change(_store.Draft with {Text=_editor.Text});
                _read.IsEnabled=!string.IsNullOrWhiteSpace(_editor.Text);
            };

            _footer=Matrix([-1,6,-1,6,-1]);
            _pause=Put(_footer,Word(Ui("定速滚动"),Ui("定速滚动"),Toggle,0,fill:Paper));
            Put(_footer,Word(Ui("从头读"),Ui("回到开头"),Restart,0,fill:Paper),2);
            _toggle=Put(_footer,Word(Ui("隐藏讲稿"),Ui("隐藏讲稿"),()=>SetVisible(!Showing),0,fill:Paper),4);
            if(!setup)controls.Children.Add(_footer);
            _clock.Changed+=Update;
            SetRows(doc.Lines);
            SetVisible(visible);
        }

        private void AttachDrag(UIElement grip)
        {
            uint? active=null;
            Point start=default;
            double x=0,y=0;
            grip.PointerPressed+=(_,e)=>
            {
                if(active!=null || !e.GetCurrentPoint(_host).Properties.IsLeftButtonPressed || !grip.CapturePointer(e.Pointer))return;
                start=e.GetCurrentPoint(_host).Position;
                x=_move.X;y=_move.Y;
                active=e.Pointer.PointerId;
                e.Handled=true;
            };
            grip.PointerMoved+=(_,e)=>
            {
                if(e.Pointer.PointerId!=active)return;
                var p=e.GetCurrentPoint(_host).Position;
                _move.X=Math.Clamp(x+p.X-start.X,0,TravelX);
                _move.Y=Math.Clamp(y+p.Y-start.Y,0,TravelY);
            };
            void End()
            {
                if(active==null)return;
                active=null;
                grip.ReleasePointerCaptures();
                _store.Change(_store.Draft with {CameraX=_move.X/Math.Max(1,TravelX),CameraY=_move.Y/Math.Max(1,TravelY)});
            }
            grip.PointerReleased+=(_,_)=>End();
            grip.PointerCanceled+=(_,_)=>End();
            grip.PointerCaptureLost+=(_,_)=>End();
        }

        private void Position()
        {
            _move.X=TravelX*_store.Draft.CameraX;
            _move.Y=TravelY*_store.Draft.CameraY;
        }

        private double ReadingFont(int size,int rows)=>
            Math.Min(size,Math.Max(12,Math.Floor((_stageWidth*9/16-72)/(rows*1.32))));

        private bool _hoverCard;
        private void SetRows(int rows)
        {
            _store.Change(_store.Draft with {Lines=rows});
            _font=ReadingFont(_store.Draft.Font,rows);
            _columns=Math.Clamp((int)Math.Floor((_card.Width-38)/_font),5,20);
            _height=Math.Ceiling(_font*1.32);
            _continuous.FontSize=_font;_continuous.LineHeight=_height;
            _scroll.Height=_height*rows;
            for(int i=0;i<3;i++)
            {
                _glyphs[i].FontSize=_font;
                _glyphs[i].Height=_glyphs[i].LineHeight=_height;
                ((Viewbox)_lines.Children[i]).Height=_height;
                var selected=i+1==rows;
                _rows[i].Background=ColorOf(selected?Blue:Well);
                _rows[i].Content=Copy((i+1).ToString(),12,selected?White:Text,600);
                _lines.Children[i].Visibility=i<rows?Visibility.Visible:Visibility.Collapsed;
            }
            Update();
        }

        private void Update()
        {
            if(_ended)return;
            bool playing=_voice?!_paused:_clock.Running;
            _listening=_voice && Showing && !Editing && !_paused && !_recordingPaused && _script.Count>0;
            _card.Visibility=Editing?Visibility.Collapsed:Visibility.Visible;
            _scroll.Visibility=_timed?Visibility.Visible:Visibility.Collapsed;
            _lines.Visibility=_timed?Visibility.Collapsed:Visibility.Visible;
            _pause.IsEnabled=Showing && !Editing && !_recordingPaused && _script.Count>0;
            void Caption(Button button,string text)
            {
                if(AutomationProperties.GetName(button)==text)return;
                button.Content=Copy(text,12.5,Text,580);
                AutomationProperties.SetName(button,text);
                ToolTipService.SetToolTip(button,text);
            }
            Caption(_toggle,Showing?Ui("隐藏讲稿"):Ui("显示讲稿"));
            Caption(_pause,playing?Ui("暂停提词"):_voice?Ui("继续跟行"):_timed?Ui("继续提词"):Ui("定速滚动"));
            _status.Text=_notice??(_store.Draft.WarnOffScript && _script.OffScript?Ui("未对上稿，可从附近一句接着读"):
                _recordingPaused?Ui("已暂停"):_voice && _paused?Ui("语音跟行已暂停"):"");
            _status.Visibility=_status.Text.Length==0?Visibility.Collapsed:Visibility.Visible;
            _up.IsEnabled=Current>0;
            _down.IsEnabled=Current+1<_script.Count;
            _up.Opacity=_down.Opacity=_hoverCard || !_listening || _notice!=null?1:.45;
            if(_timed)return;
            int rows=_store.Draft.Lines,first=_script.VisibleStart(rows);
            for(int i=0;i<rows;i++)
            {
                var line=_glyphs[i];
                bool current=first+i==_script.Index;
                string next=_script.TextAt(first+i);
                line.Opacity=current?1:.68;
                line.FontWeight=new Windows.UI.Text.FontWeight{Weight=current?(ushort)620:(ushort)400};
                if(line.Text!=next)
                {
                    line.Text=next;
                    if(!Editing && Showing && next.Length>0 && line.IsLoaded)InterfaceMotion.Cue(line);
                }
            }
        }

        private void Seek(int index)
        {
            Interlocked.Increment(ref _epoch);
            _script.CorrectLine(index);
            if(_timed)
            {
                _clock.Pause();
                _scroll.ChangeView(null,_script.Index*_height,null,true);
            }
            Update();
        }
        private void Step(int by)
        {
            int target=Current+by;
            if(_timed){_clock.Pause();_timed=false;}
            Seek(target);
        }
        private void Toggle()
        {
            if(!Showing || Editing || _recordingPaused)return;
            if(_voice){_paused=!_paused;Interlocked.Increment(ref _epoch);}
            else if(_clock.Running)_clock.Pause();
            else
            {
                if(!_timed)
                {
                    _timed=true;
                    _continuous.Text=string.Join("\n",Enumerable.Range(0,_script.Count).Select(_script.TextAt));
                    Update();
                    _host.UpdateLayout();
                    _scroll.ChangeView(null,_script.Index*_height,null,true);
                }
                _clock.Play();
            }
            Update();
        }
        private void Restart()
        {
            if(Editing)FinishEdit(false);
            SetVisible(true);
            Seek(0);
            _paused=false;
            if(_timed && !_recordingPaused)_clock.Play(true);
            Update();
        }
        internal void SetVisible(bool show)
        {
            if(!show && Editing)FinishEdit(false);
            Interlocked.Increment(ref _epoch);
            _clock.Pause();
            _host.Visibility=show?Visibility.Visible:Visibility.Collapsed;
            VisibilityChanged?.Invoke(show);
            if(!show)_store.Flush();
            else if(_script.Count==0 && !Editing)Edit();
            Update();
        }
        internal void SetVoice(bool on)
        {
            if(_voice==on)return;
            if(_timed){_script.Seek(Current);_clock.Pause();_timed=false;}
            _voice=on;_paused=false;_notice=null;
            Interlocked.Increment(ref _epoch);
            Update();
        }
        internal void RecordingPaused(bool paused)
        {
            if(_recordingPaused==paused)return;
            _recordingPaused=paused;
            Interlocked.Increment(ref _epoch);
            if(paused){_resumeClock=_clock.Running;_clock.Pause();}
            else if(_resumeClock && _timed && Showing && !Editing)_clock.Play();
            Update();
        }
        private void Edit()
        {
            if(Editing)return;
            if(_timed){_script.Seek(Current);_clock.Pause();_timed=false;}
            Interlocked.Increment(ref _epoch);
            _edit.Visibility=Visibility.Visible;
            if(_editor.Text!=_store.Draft.Text)_editor.Text=_store.Draft.Text;
            _editor.Select(Math.Min(_script.Offset,_editor.Text.Length),0);
            _read.IsEnabled=_script.Count>0;
            if (_editor.IsLoaded) _editor.Focus(FocusState.Programmatic);
            else _editor.Loaded+=FocusDraft;
            Update();
            void FocusDraft(object sender,RoutedEventArgs args)
            {
                _editor.Loaded-=FocusDraft;
                if(!_ended && Editing && Showing) _editor.Focus(FocusState.Programmatic);
            }
        }
        internal void Commit(){if(Editing)FinishEdit(false);}
        private void FinishEdit(bool fromCaret)
        {
            var prior=_script.Bookmark;
            _store.Change(_store.Draft with {Text=_editor.Text});
            _edit.Visibility=Visibility.Collapsed;
            _script=new(_editor.Text,_columns);
            _script.Restore(prior,fromCaret?_editor.SelectionStart:null);
            _paused=false;
            Interlocked.Increment(ref _epoch);
            _store.Flush();
            Update();
        }

        private int Revision()=>!_listening || _ended?-1:Volatile.Read(ref _epoch);
        private bool Chinese=>_store.Draft.Text.Take(1200).Any(c=>c is >= '\u3400' and <= '\u9FFF');
        private Action<string> Receive()
        {
            var ui=_host.DispatcherQueue;
            return text=>
            {
                int generation=Revision();
                if(generation<0)return;
                ui.TryEnqueue(()=>
                {
                    if(generation!=Revision())return;
                    _script.Hear(text);
                    Update();
                });
            };
        }
        private void Unavailable()
        {
            if(_ended)return;
            _voice=false;
            _notice=Ui("语音跟行不可用，可手动翻行");
            Update();
        }

        internal async Task Rehearse(string input,Action<float> level,CancellationToken token)
        {
            if(!_voice || _ended || Program.Inspect!=null)return;
            try {await SpeechReader.FollowPreview(input,Chinese,Revision,Receive(),level,token);}
            catch(Exception) when(token.IsCancellationRequested){ }
            catch(Exception){Unavailable();}
        }

        internal void Start(DeviceTake camera)
        {
            if(!_ended && _voice){_script.NewUtterance();_listener=Listen(camera);}
        }
        private async Task Listen(DeviceTake camera)
        {
            try {await camera.FollowPrompt(Chinese,Revision,Receive(),_stop.Token);}
            catch(OperationCanceledException) when(_stop.IsCancellationRequested){ }
            catch(Exception){Unavailable();}
        }

#if BAICUT_DIAGNOSTICS
        internal static async Task Check(Grid parent,PrompterStore settings,string folder)
        {
            var panel=Rail(10,true);
            panel.Width=368;
            panel.Padding=new(4,10,4,10);
            panel.Background=ColorOf(Chrome);
            panel.Children.Add(Copy("口播 · 合成讲稿",14,Text,620));
            var top=Matrix([-1],[0,224]);
            Put(top,new Border{Background=ColorOf(0x7A8EA1),CornerRadius=new(10)},0,1);
            panel.Children.Add(top);
            Grid.SetRowSpan(panel,2);
            parent.Children.Add(panel);
            var before=settings.Draft;
            settings.Change(before with {Text="今天我们来学习如何录制屏幕。\r\n点击左侧的字幕，\r\n就可以自动识别语音。\r\n我们下一节再见。",Font=18});
            var card=new CameraPrompt(top,panel,settings,true);
            try
            {
                await Task.Delay(180);
                if(card._glyphs[1].IsTextTrimmed)throw new InvalidOperationException("Missing end of current cue.");
                card.Step(1);
                if(card._script.Index!=1 || card._glyphs[1].Text!="点击左侧的字幕，")
                    throw new InvalidOperationException("Cannot step camera cues.");
                var origin=card.Bookmark;
                card.RecordingPaused(true);
                if(card.Revision()>=0)throw new InvalidOperationException("Paused prompt still listening.");
                card.RecordingPaused(false);
                card.Edit();
                if(card._editor.SelectionStart!=card._editor.Text.IndexOf("点击左侧",StringComparison.Ordinal))
                    throw new InvalidOperationException("WinUI caret is not at the start of the current cue.");
                card.SetRows(2);card.SetRows(3);
                await Task.Delay(100);
                await Inspection.SaveAsync(panel,folder,"prompt-edit");
                card.FinishEdit(false);
                if(card.Bookmark!=origin)throw new InvalidOperationException("Done moved the cue.");
                card.Edit();
                card._editor.Select(0,0);
                card.FinishEdit(true);
                if(card._script.Index!=0 || card._paused)throw new InvalidOperationException("Cannot resume from the caret.");
                var fixture=Path.Combine(folder,"prompt.zh.pcm");
                if(File.Exists(fixture))
                {
                    var data=File.ReadAllBytes(fixture);
                    if(data.Length==0 || data.Length>128000)throw new InvalidDataException("Expected a short synthetic phrase.");
                    // Exercise the live 48 kHz stereo tap with this same synthetic
                    // 16 kHz phrase before sending it to the actual local model.
                    var tap = new SpeechWindow();
                    var input = new short[SpeechWindow.Capacity * 6];
                    for (int i = 0; i < data.Length / 2; i++)
                        input.AsSpan(input.Length - 6 * (data.Length / 2 - i), 6).Fill(BitConverter.ToInt16(data, 2 * i));
                    for (int start = 0; start < input.Length; start += 960)
                        tap.PushStereo48(input.AsSpan(start, 960), 1);
                    var sample = new float[SpeechWindow.Capacity];
                    if (!tap.Take(sample, 1)) throw new InvalidDataException("Live microphone window was silent.");
                    async IAsyncEnumerable<float[]> Phrase(){await Task.Yield();yield return sample;}
                    string recognized="";
                    await Task.Run(()=>SpeechReader.FollowPrompt(Phrase(),true,text=>recognized=text,CancellationToken.None));
                    card._script.Hear(recognized);
                    Program.Trace($"Synthetic recognition {recognized}, next line {card._script.Index}");
                    if(card._script.Index!=1)throw new InvalidOperationException("Speech did not advance to the next line.");
                }
                else card.Step(1);
                card.Update();
                await Task.Delay(120);
                await Inspection.SaveAsync(panel,folder,"camera-prompt");
            }
            finally
            {
                card.Stop();
                settings.Change(before);
                settings.Flush();
                parent.Children.Remove(panel);
            }
        }
#endif

        internal void Stop()
        {
            if(_ended)return;
            _ended=true;
            _stop.Cancel();
            _clock.Pause();
            if(_edit.Visibility==Visibility.Visible)_store.Change(_store.Draft with {Text=_editor.Text});
            _store.Flush();
            if(_listener==null)_stop.Dispose();
            else _=_listener.ContinueWith(_=>_stop.Dispose(),TaskScheduler.Default);
        }
    }
}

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
        private readonly Grid _host;
        private readonly Border _card;
        private readonly StackPanel _lines=Rail(0,true);
        private readonly TextBlock _continuous;
        private readonly ScrollViewer _scroll;
        private readonly PrompterScroll _clock;
        private readonly TextBlock _status=Copy("",12,Sub);
        private readonly double _height;
        private readonly TranslateTransform _move=new();
        private readonly TextBox _editor;
        private readonly Grid _edit;
        private readonly Button _pause,_toggle;
        private PrompterScript _script;
        private bool _voice;
        private volatile bool _paused,_ended;
        private readonly int _columns;
        private readonly CancellationTokenSource _stop=new();
        private int _epoch;
        private double TravelX=>Math.Max(0,_host.ActualWidth-_card.ActualWidth-16);
        private double TravelY=>Math.Max(0,_host.ActualHeight-_card.ActualHeight-16);

        internal CameraPrompt(Grid preview,StackPanel controls,PrompterStore store,bool voice)
        {
            _store=store;
            _voice=voice;
            var doc=store.Draft;
            _columns=Math.Clamp((int)Math.Floor(304d/doc.Font),5,20);
            _script=new(doc.Text,_columns);
            _height=Math.Ceiling(doc.Font*1.32);
            _host=Put(preview,new Grid(),0,1);
            var stack=Rail(0,true);
            _card=Put(_host,new Border
            {
                Child=stack,Width=340,Padding=new Thickness(14,0,14,9),CornerRadius=new CornerRadius(12),
                VerticalAlignment=VerticalAlignment.Top,HorizontalAlignment=HorizontalAlignment.Left,
                Margin=new Thickness(8),RenderTransform=_move,BorderThickness=new(1),
                BorderBrush=ColorOf(0xFFFFFF,38),Background=ColorOf(0x0A0B0E,(byte)Math.Round(208*doc.Opacity))
            });
            var bar=Matrix([28,28,-1,28],[27]);
            stack.Children.Add(bar);
            void ButtonAt(int col,string icon,string label,Action click)
            {
                var b=ActionKey(Symbol(icon,13,White),label,click,26,24,0x323337);
                Put(bar,b,col);
            }
            ButtonAt(0,"\uE70E","上一行",()=>Step(-1));
            ButtonAt(1,"\uE70D","下一行",()=>Step(1));
            ButtonAt(3,"\uE70F","编辑稿件",Edit);
            var grip=Put(bar,new Grid{Background=ColorOf(0,0)},2);
            grip.Children.Add(new Border{Background=ColorOf(White,100),Width=26,Height=3,CornerRadius=new(2)});
            AttachDrag(grip);
            _host.SizeChanged+=(_,_)=>Position();
            _card.SizeChanged+=(_,_)=>Position();
            _continuous=Copy("",doc.Font,White,540);
            _continuous.LineHeight=_height;
            _continuous.LineStackingStrategy=LineStackingStrategy.BlockLineHeight;
            _continuous.VerticalAlignment=VerticalAlignment.Top;
            _continuous.TextTrimming=TextTrimming.None;
            _scroll=new ScrollViewer{Content=_continuous,Height=doc.Lines*_height,VerticalScrollBarVisibility=ScrollBarVisibility.Hidden,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
            _clock=new(_scroll,_store);
            _clock.Attach();
            stack.Children.Add(_scroll);
            stack.Children.Add(_lines);
            for(int i=0;i<doc.Lines;i++)
            {
                var text=Copy("",doc.Font,White,560);
                text.Height=_height;
                text.LineHeight=_height;
                text.LineStackingStrategy=LineStackingStrategy.BlockLineHeight;
                _lines.Children.Add(text);
            }
            _edit=Put(_host,Matrix([-1],[ -1,38]));
            _edit.Visibility=Visibility.Collapsed;
            _edit.Background=ColorOf(Paper);
            _editor=Put(_edit,new TextBox{AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,MaxLength=PrompterDraft.TextLimit,
                FontSize=17,PlaceholderText="写下或粘贴稿件…"});
            AutomationProperties.SetName(_editor,"编辑口播稿");
            var actions=Put(_edit,Matrix([-1,8,-1]),0,1);
            Put(actions,Word("从光标处读","从光标处读",()=>FinishEdit(true),0,primary:true));
            Put(actions,Word("完成","保留当前位置",()=>FinishEdit(false),0,fill:Well),2);

            var row=Matrix([-1,6,-1,6,-1]);
            _pause=Put(row,Word("暂停提词","暂停或继续提词",Toggle,0,fill:Paper));
            Put(row,Word("从头读","回到开头",Restart,0,fill:Paper),2);
            _toggle=Put(row,Word("隐藏讲稿","隐藏讲稿",ToggleVisible,0,fill:Paper),4);
            _clock.Changed+=Update;
            controls.Children.Add(row);
            controls.Children.Add(_status);
            Rebuild();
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

        private void Rebuild()
        {
            _scroll.Visibility=_voice?Visibility.Collapsed:Visibility.Visible;
            _lines.Visibility=_voice?Visibility.Visible:Visibility.Collapsed;
            if(!_voice)_continuous.Text=string.Join("\n",Enumerable.Range(0,_script.Count).Select(_script.TextAt));
            Update();
        }
        private void Update()
        {
            bool playing=_voice?!_paused:_clock.Running;
            string visibility=_host.Visibility==Visibility.Visible?"隐藏讲稿":"显示讲稿";
            _toggle.Content=Copy(visibility,12.5,Text,580);
            AutomationProperties.SetName(_toggle,visibility);
            ToolTipService.SetToolTip(_toggle,visibility);
            _pause.Content=Copy(playing?"暂停提词":"继续提词",12.5,Text,580);
            AutomationProperties.SetName(_pause,playing?"暂停提词":"继续提词");
            _status.Text=_voice?(_script.OffScript?"未对上稿，可从附近一句接着读":_paused?"语音跟行已暂停":"本机语音跟行 · 点击上下箭头翻行"):
                $"定速 {_store.Draft.Speed:0.##}× · 可手动翻行，讲稿仅自己可见";
            if(!_voice)return;
            for(int i=0;i<_lines.Children.Count;i++)
            {
                int offset=i-(_lines.Children.Count==3?1:0);
                var line=(TextBlock)_lines.Children[i];
                line.Text=_script.TextAt(_script.Index+offset);
                line.Opacity=offset==0?1:.68;
            }
        }

        private int Current=>_voice?_script.Index:(int)Math.Round(_scroll.VerticalOffset/_height);
        private void Seek(int index)
        {
            Interlocked.Increment(ref _epoch);
            _script.Seek(index);
            if(!_voice)
            {
                _clock.Pause();
                _scroll.ChangeView(null,_script.Index*_height,null,true);
            }
            Update();
        }
        private void Step(int by)=>Seek(Current+by);
        private void Toggle()
        {
            if(_edit.Visibility==Visibility.Visible){FinishEdit(true);return;}
            if(_host.Visibility==Visibility.Collapsed)_host.Visibility=Visibility.Visible;
            if(_voice){_paused=!_paused;Interlocked.Increment(ref _epoch);}
            else if(_clock.Running)_clock.Pause();else _clock.Play();
            Update();
        }
        private void Restart()
        {
            if(_edit.Visibility==Visibility.Visible)FinishEdit(false);
            _host.Visibility=Visibility.Visible;
            Seek(0);
            _paused=false;
            if(!_voice)_clock.Play(true);
            Update();
        }
        private void ToggleVisible()
        {
            if(_edit.Visibility==Visibility.Visible)FinishEdit(false);
            _paused=true;
            Interlocked.Increment(ref _epoch);
            _clock.Pause();
            _host.Visibility=_host.Visibility==Visibility.Visible?Visibility.Collapsed:Visibility.Visible;
            Update();
        }
        private void Edit()
        {
            _paused=true;
            _clock.Pause();
            Seek(Current);
            _edit.Visibility=Visibility.Visible;
            _editor.Text=_store.Draft.Text;
            _editor.Select(Math.Min(_script.Offset,_editor.Text.Length),0);
            _editor.Focus(FocusState.Programmatic);
        }
        private void FinishEdit(bool fromCaret)
        {
            int offset=fromCaret?_editor.SelectionStart:_script.Offset;
            _store.Change(_store.Draft with {Text=_editor.Text});
            _edit.Visibility=Visibility.Collapsed;
            _script=new(_editor.Text,_columns);
            _script.SeekOffset(offset);
            Rebuild();
            _host.UpdateLayout();
            Seek(_script.Index);
            if(fromCaret)
            {
                _paused=false;
                if(!_voice)_clock.Play();
                Update();
            }
        }

        private Task? _listener;
        public void Start(DeviceTake camera)
        {
            if(_ended)return;
            if(!_voice){_clock.Play();return;}
            _listener=Listen(camera);
        }

        private async Task Listen(DeviceTake camera)
        {
            var ui=_host.DispatcherQueue;
            try
            {
                bool chinese=_store.Draft.Text.Take(1200).Any(c=>c is >= '\u3400' and <= '\u9FFF');
                await camera.FollowPrompt(chinese,()=>_paused || _ended?-1:Volatile.Read(ref _epoch),text=>
                {
                    int generation=Volatile.Read(ref _epoch);
                    ui.TryEnqueue(() =>
                    {
                        if(_ended || _paused || generation!=_epoch)return;
                        _script.Hear(text);
                        Update();
                    });
                },_stop.Token);
            }
            catch(OperationCanceledException) when(_stop.IsCancellationRequested){ }
            catch(Exception)
            {
                if(_ended)return;
                _voice=false;
                Rebuild();
                _host.UpdateLayout();
                Seek(_script.Index);
                _status.Text="语音跟行不可用，可手动翻行或点击继续提词";
            }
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
            settings.Change(before with {Text="今天我们来学习如何录制屏幕。\r\n点击左侧的字幕，\r\n就可以自动识别语音。\r\n我们下一节再见。",Font=20});
            var card=new CameraPrompt(top,panel,settings,true);
            try
            {
                await Task.Delay(180);
                card.Step(1);
                if(card._script.Index!=1 || ((TextBlock)card._lines.Children[1]).Text!="点击左侧的字幕，")
                    throw new InvalidOperationException("Cannot step camera cues.");
                card.Edit();
                card._editor.Select(0,0);
                card.FinishEdit(true);
                if(card._script.Index!=0 || card._paused)throw new InvalidOperationException("Cannot resume from the caret.");
                var fixture=Path.Combine(folder,"prompt.zh.pcm");
                if(File.Exists(fixture))
                {
                    var data=File.ReadAllBytes(fixture);
                    if(data.Length==0 || data.Length>128000)throw new InvalidDataException("Expected a short synthetic phrase.");
                    var sample=new float[64000];
                    for(int i=0;i<data.Length/2;i++)sample[sample.Length-data.Length/2+i]=BitConverter.ToInt16(data,2*i)/32768f;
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

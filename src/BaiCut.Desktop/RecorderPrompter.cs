using BaiCut.Core;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace BaiCut.Desktop;

internal sealed partial class RecorderWindow
{
    private readonly PrompterStore _script;
    private ScriptWindow? _prompt;
    private bool _promptBlocked;
    private bool PromptOpen=>_script.Draft.Open && !_promptBlocked;

    private void TogglePrompt()
    {
        _sheet=Sheet.None;
        _toast=null;
        _promptBlocked=false;
        _script.Change(_script.Draft with {Open=_prompt?.IsShowing!=true});
        _script.Flush();
        Render(false);
    }

    private void SyncPrompt()
    {
        if(_closing)return;
        if(_studioMode==1 || !_script.Draft.CanShow(Phase,_screenCapture,true))
        {
            _prompt?.Suspend();
            _promptBlocked=false;
            return;
        }
        if(_promptBlocked)return;
        try
        {
            _prompt??=new ScriptWindow(this);
            if(_prompt.Present(_screenCapture)){_prompt.SyncSpeech();return;}
        }
        catch(Exception ex){Program.Trace("Prompter unavailable "+ex.GetType().Name);}
        _promptBlocked=true;
        _prompt?.Suspend();
        DispatcherQueue.TryEnqueue(()=>
        {
            if(!_closing && _promptBlocked)Toast(_screenCapture?
                Ui("无法排除提词器，讲稿已隐藏"):Ui("提词器暂时无法打开"));
        });
    }

    // Separate top-level HWND. Never attach script content to a captured
    // surface or to the camera stream. Keep only the background translucent.
    private sealed partial class ScriptWindow : Window
    {
        private readonly RecorderWindow _owner;
        private readonly PrompterStore _store;
        private readonly nint _handle;
        private readonly Grid _page=new();
        private readonly Grid _root=new(){CornerRadius=new(16)};
        private readonly Grid _tools=new(){Height=44,Margin=new(6,0,6,0)};
        private readonly TextBox _text;
        private readonly ScrollViewer _view;
        private readonly PrompterScroll _scroll;
        private bool _shutdown,_loading,_dark;
        private PanelShape? _outline;
        private readonly DispatcherQueueTimer _tracking;
        private readonly PanelDrag _drag=new();
        private UIElement? _grip;
        private uint _pointer;
        private bool _resize,_mouse;
        private double Scale=>Math.Max(1,Native.GetDpiForWindow(_handle)/96d);
        private int Pixel(double dip)=>(int)Math.Round(dip*Scale);
        private PrompterDraft Draft=>_store.Draft;
        internal bool IsShowing=>!_shutdown && AppWindow.IsVisible;

        internal ScriptWindow(RecorderWindow owner)
        {
            _owner=owner;
            _store=owner._script;
            Title=Ui("BaiCut · 提词器");
            BaiCutBrand.Apply(this);
            _handle=WinRT.Interop.WindowNative.GetWindowHandle(this);
            var presenter=OverlappedPresenter.Create();
            presenter.IsAlwaysOnTop=true;
            presenter.IsMaximizable=presenter.IsMinimizable=presenter.IsResizable=false;
            presenter.SetBorderAndTitleBar(false,false);
            AppWindow.SetPresenter(presenter);
            AppWindow.IsShownInSwitchers=false;
            SystemBackdrop=new TransparentBackdrop();
            // One rounded surface only. The old shadow bitmap covered the sheet
            // itself and leaked through the translucent background at every edge.
            int off=1, noBorder=unchecked((int)0xfffffffe);
            Native.DwmSetWindowAttribute(_handle,2,ref off,sizeof(int));
            Native.DwmSetWindowAttribute(_handle,33,ref off,sizeof(int));
            Native.DwmSetWindowAttribute(_handle,34,ref noBorder,sizeof(int));
            _tracking=DispatcherQueue.CreateTimer();
            _tracking.Interval=TimeSpan.FromMilliseconds(12);
            _tracking.Tick+=(_,_)=>TrackMouse();
            _root.RowDefinitions.Add(new(){Height=new GridLength(44.5)});
            _root.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
            _root.RowDefinitions.Add(new(){Height=new GridLength(46)});
            _root.Children.Add(_tools);
            _root.Children.Add(new Border{Height=.5,VerticalAlignment=VerticalAlignment.Bottom,Margin=new(14,0,14,0),Background=owner.Hairline});
            _text=new TextBox
            {
                Text=Draft.Text,FontSize=Draft.Font,MaxLength=PrompterDraft.TextLimit,
                AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,IsSpellCheckEnabled=false,IsTextPredictionEnabled=false,
                Background=Empty,BorderBrush=Empty,BorderThickness=new(0),CornerRadius=new(0),
                Padding=new(10,10,10,14),VerticalContentAlignment=VerticalAlignment.Top,IsTextScaleFactorEnabled=false,
                PlaceholderText=Ui("写下或粘贴要讲的内容…")
            };
            foreach(var key in new[]{"TextControlBackground","TextControlBackgroundPointerOver","TextControlBackgroundFocused",
                "TextControlBorderBrush","TextControlBorderBrushPointerOver","TextControlBorderBrushFocused"})
                _text.Resources[key]=Empty;
            AutomationProperties.SetName(_text,Ui("提词器文稿"));
            ScrollViewer.SetVerticalScrollBarVisibility(_text,ScrollBarVisibility.Disabled);
            ScrollViewer.SetHorizontalScrollBarVisibility(_text,ScrollBarVisibility.Disabled);
            _view=new ScrollViewer{Content=_text,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Margin=new(6,0,6,5)};
            _view.SizeChanged+=(_,_)=>_text.MinHeight=Math.Max(0,_view.ActualHeight);
            Grid.SetRow(_readingLine,1);
            _root.Children.Add(_readingLine);
            Grid.SetRow(_view,1);
            _root.Children.Add(_view);
            _scroll=new(_view,_store);
            _scroll.Attach();
            _scroll.Changed+=UpdatePlay;
            _text.TextChanged+=(_,_) =>
            {
                if(_loading || Draft.Text==_text.Text)return;
                ManualScroll();
                _scroll.Pause();
                bool empty=Draft.Text.Length==0;
                _store.Change(Draft with {Text=_text.Text});
                ++_layoutVersion;
                if(empty!=(_text.Text.Length==0)){UpdatePlay();Footer();}
            };
            _text.PreviewKeyDown+=(_,e)=>
            {
                _scroll.Pause();
                if (e.Key==Windows.System.VirtualKey.Enter &&
                    (Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Control) &
                     Windows.UI.Core.CoreVirtualKeyStates.Down)!=0)
                {
                    e.Handled=true;
                    bool fromCaret=(Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Shift) & Windows.UI.Core.CoreVirtualKeyStates.Down)!=0;
                    _=BeginCard(fromCaret);
                }
            };
            _view.AddHandler(UIElement.PointerWheelChangedEvent,new PointerEventHandler((_,_)=>ManualScroll()),true);
            _text.AddHandler(UIElement.PointerPressedEvent,new PointerEventHandler((_,_)=>ManualScroll()),true);
            var corner=new ResizeHandle{Width=18,Height=18,Background=Empty,HorizontalAlignment=HorizontalAlignment.Right,
                VerticalAlignment=VerticalAlignment.Bottom};
            Grid.SetRow(corner,2);
            _root.Children.Add(corner);
            AttachGrip(corner,true);
            _page.Children.Add(_root);
            BuildCard();
            Style();
            _page.AddHandler(UIElement.KeyDownEvent,new KeyEventHandler((_,e)=>
            {
                if(e.Key!=Windows.System.VirtualKey.Escape || e.Handled || !IsShowing)return;
                e.Handled=true;
                _owner.TogglePrompt();
            }),true);
            Content=_page;
            AppWindow.Closing+=(_,e)=>
            {
                if(_shutdown)return;
                e.Cancel=true;
                if(IsShowing)DispatcherQueue.TryEnqueue(()=>{if(IsShowing)_owner.TogglePrompt();});
            };
            Activated+=(_,e)=>
            {
                if(e.WindowActivationState!=WindowActivationState.Deactivated || _shutdown)return;
                EndDrag();
                _store.Flush();
            };
            AppWindow.Changed+=(_,e)=>
            {
                if(!IsShowing || (!e.DidPositionChange && !e.DidSizeChange))return;
                if(e.DidSizeChange || Scale!=_lastShapeScale)Shape();
            };
        }

        private Button _play=null!,_smaller=null!,_larger=null!;
        private TextBlock _rate=null!;
        private void UpdatePlay()
        {
            bool running=_scroll.Running;
            string hint=running?Ui("暂停滚动"):Ui("开始滚动");
            _play.Content=_owner.Icon(running?"pause":"play",_owner.Inverse,14);
            AutomationProperties.SetName(_play,hint);
            ToolTipService.SetToolTip(_play,hint);
            _play.IsEnabled=Draft.Text.Length>0;
            _play.Opacity=_play.IsEnabled?1:.42;
        }

        private void BackgroundOnly()=>
            _root.Background=Ink(_dark?0x171719u:0xFFFFFFu,(byte)Math.Round(Draft.Opacity*255));

        private void FontStep(int delta)
        {
            _store.Change(Draft with {Font=Math.Clamp(Draft.Font+delta,16,40)});
            _text.FontSize=Draft.Font;
            _smaller.IsEnabled=Draft.Font>16;
            _larger.IsEnabled=Draft.Font<40;
        }

        // RecorderMemo uses the EditorSlider rail, with a native accessible
        // slider for pointer capture, keyboard steps and assistive technology.
        private Grid OpacityControl()
        {
            var host=new Grid{Width=58,Height=28,Margin=new(8,0,8,0),VerticalAlignment=VerticalAlignment.Center};
            var pad=new Slider{Minimum=55,Maximum=100,StepFrequency=1,SmallChange=1,LargeChange=5,
                Value=Math.Round(Draft.Opacity*100),MinWidth=0,Width=58,Height=28,
                Opacity=0,IsThumbToolTipEnabled=false};
            AutomationProperties.SetName(pad,Ui("提词器背景不透明度"));
            var track=Row(58,28);
            track.IsHitTestVisible=false;
            Place(track,Box(58,3,1.5,Ink(_dark?0xffffffu:0x181c24u,36)),0,12.5);
            var fill=Place(track,Box(7,3,1.5,_owner.Accent),0,12.5);
            var thumb=Place(track,Box(14,14,7,Ink(0xffffff)),0,7);
            thumb.BorderThickness=new(.5);
            thumb.BorderBrush=Ink(0,36);
            var readout=_owner.Label("",11,_owner.Secondary,580);
            readout.HorizontalAlignment=HorizontalAlignment.Center;
            readout.Visibility=Visibility.Collapsed;
            _tools.Children.Add(readout);
            void Paint()
            {
                double center=7+44*(pad.Value-55)/45;
                Canvas.SetLeft(thumb,center-7);
                fill.Width=center;
                readout.Text=$"{pad.Value:0}%";
            }
            void Highlight(bool show)
            {
                readout.Visibility=show && _tools.ActualWidth>340?Visibility.Visible:Visibility.Collapsed;
                thumb.BorderBrush=Ink(0,show?(byte)72:(byte)36);
            }
            pad.ValueChanged+=(_,e)=>{_store.Change(Draft with {Opacity=e.NewValue/100});Paint();BackgroundOnly();};
            pad.PointerEntered+=(_,_)=>Highlight(true);
            pad.PointerExited+=(_,_)=>Highlight(false);
            pad.GotFocus+=(_,_)=>Highlight(true);
            pad.LostFocus+=(_,_)=>Highlight(false);
            pad.AddHandler(UIElement.DoubleTappedEvent,new DoubleTappedEventHandler((_,e)=>{pad.Value=92;e.Handled=true;}),true);
            host.Children.Add(track);
            host.Children.Add(pad);
            Paint();
            return host;
        }

        private void Style()
        {
            var ui=_owner;
            _dark=ui.Dark;
            _root.RequestedTheme=_dark?ElementTheme.Dark:ElementTheme.Light;
            _text.Foreground=ui.TextInk;
            _text.PlaceholderForeground=ui.Muted;
            Footer();
            BackgroundOnly();
            _tools.Children.Clear();
            var handle=new DragHandle{Background=Empty};
            AttachGrip(handle,false);
            _tools.Children.Add(handle);
            StackPanel Group(HorizontalAlignment side)
            {
                var stack=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=side,VerticalAlignment=VerticalAlignment.Center};
                _tools.Children.Add(stack);
                return stack;
            }
            var left=Group(HorizontalAlignment.Left);
            _play=ui.Key(ui.Icon("play",ui.Inverse,14),26,26,Ui("开始滚动"),()=>
            {
                ManualScroll();
                _resumeMemo=false;
                if(_scroll.Running)_scroll.Pause();else _scroll.Play();
            },ui.Accent,ui.Accent,13,false);
            _play.Margin=new(5,0,5,0);
            left.Children.Add(_play);
            UpdatePlay();
            _rate=ui.Label($"{Draft.Speed:0.##}×",12,ui.TextInk,600);
            var speed=ui.Key(_rate,46,30,Ui("滚动速度"),()=>{});
            var menu=InterfaceMotion.Menu();
            menu.Placement=Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.Bottom;
            foreach(double rate in PrompterDraft.Rates)
            {
                var item=new ToggleMenuFlyoutItem{Text=$"{rate:0.##}×",IsChecked=Draft.Speed==rate};
                item.Click+=(_,_) =>
                {
                    foreach(var option in menu.Items.OfType<ToggleMenuFlyoutItem>())option.IsChecked=option==item;
                    _store.Change(Draft with {Speed=rate});
                    _rate.Text=item.Text;
                };
                menu.Items.Add(item);
            }
            speed.Flyout=menu;
            left.Children.Add(speed);
            _voiceButton=ui.Key(ui.Icon("mic",ui.Secondary,15),30,30,Ui("开启语音跟行"),ToggleVoice);
            left.Children.Add(_voiceButton);
            UpdateVoiceButton();
            var right=Group(HorizontalAlignment.Right);
            _smaller=ui.Key(ui.Label("A",13,ui.Secondary,600),30,30,Ui("缩小提词器字号"),()=>FontStep(-2));
            _larger=ui.Key(ui.Label("A",19,ui.Secondary,580),30,30,Ui("放大提词器字号"),()=>FontStep(2));
            right.Children.Add(_smaller);
            right.Children.Add(_larger);
            FontStep(0);
            right.Children.Add(OpacityControl());
            right.Children.Add(ui.Key(ui.Icon("close",ui.Secondary,14),30,30,Ui("收起提词器"),ui.TogglePrompt));
        }

#if BAICUT_DIAGNOSTICS
        internal async Task Check(string folder)
        {
            if(!IsShowing || !Protected())throw new InvalidOperationException("Script display exclusion was not confirmed.");
            for(int i=0;i<30 && !_text.IsLoaded;i++)await Task.Delay(25);
            if(!_text.IsLoaded)throw new InvalidOperationException("Script did not load.");
            _text.Text="今天，我们从一段录屏开始。\r\n\r\n选好窗口，按下录制。把想说的话写在这里，点击播放，让讲稿跟着你的节奏慢慢滚动。\r\n\r\n讲完一句，停一停。\r\n\r\n说错了也不用重来。按下标记键，再讲一遍。回到剪辑台，就能从标记处开始剪。\r\n\r\n最后，我们一起看成片。";
            await Task.Delay(350);
            Program.Trace($"Script text {_text.Text.Length}, saved {Draft.Text.Length}, content {_text.ActualWidth} x {_text.ActualHeight}, viewport {_view.ViewportHeight}, limit {_view.ScrollableHeight}, play {_play.IsEnabled}");
            if(_root.ActualWidth>0)await Inspection.SaveAsync(_root,folder,"prompter");
            if(_view.ScrollableHeight<=20 || !_play.IsEnabled)throw new InvalidOperationException("Script viewport did not measure.");
            _scroll.Play();
            await Task.Delay(480);
            _scroll.Pause();
            var y=_view.VerticalOffset;
            if(y<1 || y>35)throw new InvalidOperationException("Script did not follow presentation time "+y);
            FontStep(2);
            _store.Flush();
            var copy=new PrompterStore(DispatcherQueue);
            if(copy.Draft.Text!=_text.Text || copy.Draft.Font!=24 || !copy.Draft.Open)throw new InvalidOperationException("Script preferences lost.");
            var script=new PrompterScript(_text.Text,16);
            script.Seek(script.Count-1);
            Reveal(script);
            if(_readingLine.Visibility!=Visibility.Visible)throw new InvalidOperationException("No live prompt indicator.");
            _readingLine.Visibility=Visibility.Collapsed;
            Program.Trace($"Script excluded, saved, advanced {y:0.0} DIP");
            await EditorWindow.CameraPrompt.Check(_root,_store,folder);
            if(File.Exists(Path.Combine(folder,"card.bench")))await CheckReadingCard(folder);
        }
#endif

        internal bool Protected()=>GetWindowDisplayAffinity(_handle,out uint value) && value==0x11;
        internal bool Present(bool screen)
        {
            if(!Protected() && (!Native.SetWindowDisplayAffinity(_handle,0x11) || !Protected()) && screen)
                return false;
            if(IsShowing)
            {
                if(_dark!=_owner.Dark)Style();
                return true;
            }
            if(_text.Text!=Draft.Text)
            {
                _cardMode=false; _savedLine=null;
                _card.Visibility=Visibility.Collapsed; _root.Visibility=Visibility.Visible;
                _loading=true;
                _text.Text=Draft.Text;
                _loading=false;
                _scroll.StartOver();
            }
            Style();
            var work=Native.WorkArea(_owner._hwnd);
            bool saved=Draft.Left.HasValue && Draft.Top.HasValue;
            if(saved && Native.WorkAt(new PointInt32(Draft.Left!.Value+Pixel(50),Draft.Top!.Value+Pixel(24))) is { } previous)
                work=previous;
            else saved=false;
            int pad=Pixel(12);
            var desired=DesiredSize();
            int width=Math.Min(desired.Width,Math.Max(1,work.Width-2*pad));
            int height=Math.Min(desired.Height,Math.Max(1,work.Height-2*pad));
            var bar=_owner._to;
            int x=saved?Draft.Left!.Value:bar.X+bar.Width-Pixel(Pad)-width;
            int y=saved?Draft.Top!.Value:bar.Y+Pixel(Pad-14)-height;
            if(!saved && y<work.Top+pad)y=bar.Y+bar.Height-Pixel(Pad-14);
            x=Clamp(x,work.Left+pad,work.Right-width-pad);
            y=Clamp(y,work.Top+pad,work.Bottom-height-pad);
            if(Program.Inspect!=null){x=-4400;y=-2300;}
            AppWindow.MoveAndResize(new(x,y,width,height));
            Shape();
            AppWindow.Show(false);
            Shape();
            if(_cardMode)UpdateCard(false);
            if(_owner._motion)InterfaceMotion.Cue(_page,180);
            return true;
        }

        private double _lastShapeScale;
        private SizeInt32 DesiredSize()
        {
            // The outer WinUI HWND may still include invisible resize insets.
            int dx=0,dy=0;
            if(Native.GetClientRect(_handle,out var rect) && rect.Width>0 && rect.Height>0)
            {
                dx=Math.Clamp(AppWindow.Size.Width-rect.Width,0,Pixel(24));
                dy=Math.Clamp(AppWindow.Size.Height-rect.Height,0,Pixel(24));
            }
            int width=_cardMode?_layout.Width:Draft.Width;
            int height=_cardMode?(_notice.Visibility==Visibility.Visible?_layout.WithNotice:_layout.Height):Draft.Height;
            return new(Pixel(width)+dx,Pixel(height)+dy);
        }

        private void Shape()
        {
            var size=AppWindow.Size;
            PointInt32 origin=new();
            if(size.Width<=0 || size.Height<=0 || !Native.GetWindowRect(_handle,out var bounds) ||
                !Native.GetClientRect(_handle,out var client) || !Native.ClientToScreen(_handle,ref origin) ||
                client.Width<=0 || client.Height<=0)return;
            int left=origin.X-bounds.Left,top=origin.Y-bounds.Top;
            _lastShapeScale=Scale;
            var face=new PanelFace(left,top,left+client.Width,top+client.Height,Pixel(_cardMode?12:16));
            var outline=new PanelShape(size.Width,size.Height,face,null,0,_dark);
            if(_outline!=outline){outline.Apply(_handle);_outline=outline;}
        }

        internal void Suspend()
        {
            ++_layoutVersion;
            _autoLine.Stop();
            _resumeMemo=_resumeTimed=false;
            StopSpeech();
            if(!Draft.Open)_voiceArmed=false;
            if(!IsShowing)return;
            _scroll.Pause();
            EndDrag();
            AppWindow.Hide();
            _store.Flush();
        }

        internal void Shutdown()
        {
            if(_shutdown)return;
            Suspend();
            _shutdown=true;
            _tracking.Stop();
            Close();
        }

        private sealed partial class ResizeHandle : Grid
        {
            public ResizeHandle()=>ProtectedCursor=Microsoft.UI.Input.InputSystemCursor.Create(
                Microsoft.UI.Input.InputSystemCursorShape.SizeNorthwestSoutheast);
        }

        private void AttachGrip(UIElement element,bool resize)
        {
            element.PointerPressed+=(_,e)=>
            {
                var p=e.GetCurrentPoint(_root);
                if(_drag.Active || !p.Properties.IsLeftButtonPressed)return;
                _mouse=e.Pointer.PointerDeviceType==Microsoft.UI.Input.PointerDeviceType.Mouse;
                var at=new PointInt32(Pixel(p.Position.X),Pixel(p.Position.Y));
                if(!Native.ClientToScreen(_handle,ref at) || (_mouse && !Native.PrimaryButtonDown()) ||
                    !element.CapturePointer(e.Pointer))return;
                _grip=element;
                _pointer=e.Pointer.PointerId;
                _resize=resize;
                _drag.Begin(_pointer,at.X,at.Y,resize?AppWindow.Size.Width:AppWindow.Position.X,
                    resize?AppWindow.Size.Height:AppWindow.Position.Y);
                if(_mouse)_tracking.Start();
                e.Handled=true;
            };
            element.PointerMoved+=(_,e)=>
            {
                if(!_drag.Active || _pointer!=e.Pointer.PointerId)return;
                if(_mouse){TrackMouse();return;}
                var p=e.GetCurrentPoint(_root);
                var at=new PointInt32(Pixel(p.Position.X),Pixel(p.Position.Y));
                if(!p.IsInContact || !Native.ClientToScreen(_handle,ref at)){EndDrag();return;}
                MoveHeld(at);
            };
            element.PointerReleased+=(_,e)=>{if(e.Pointer.PointerId==_pointer)EndDrag();};
            element.PointerCaptureLost+=(_,_)=>EndDrag();
            element.PointerCanceled+=(_,_)=>EndDrag();
        }

        private void TrackMouse()
        {
            if(!_drag.Active)return;
            if(!Native.PrimaryButtonDown() || !Native.GetCursorPos(out var at)){EndDrag();return;}
            MoveHeld(at);
        }

        private void MoveHeld(PointInt32 at)
        {
            if(!_drag.Move(_pointer,at.X,at.Y,true,out int x,out int y))return;
            if(!_resize){Native.SetWindowPos(_handle,0,x,y,0,0,0x0015);return;}
            var work=Native.WorkArea(_handle);
            var pos=AppWindow.Position;
            AppWindow.Resize(new(Clamp(x,Pixel(300),Math.Min(work.Right-pos.X-Pixel(12),Pixel(760))),
                Clamp(y,Pixel(280),Math.Min(work.Bottom-pos.Y-Pixel(12),Pixel(1000)))));
        }

        private void EndDrag()
        {
            if(!_drag.Active)return;
            _tracking.Stop();
            _drag.Cancel();
            _grip?.ReleasePointerCaptures();
            _grip=null;
            var work=Native.WorkArea(_handle);
            int margin=Pixel(12);
            int width=Math.Min(AppWindow.Size.Width,Math.Max(1,work.Width-2*margin));
            int height=Math.Min(AppWindow.Size.Height,Math.Max(1,work.Height-2*margin));
            int left=Clamp(AppWindow.Position.X,work.Left+margin,work.Right-margin-width);
            int top=Clamp(AppWindow.Position.Y,work.Top+margin,work.Bottom-margin-height);
            AppWindow.MoveAndResize(new(left,top,width,height));
            Shape();
            var next=Draft with {Left=left,Top=top};
            if (_resize && !_cardMode && Native.GetClientRect(_handle,out var client))
                next=next with {Width=(int)Math.Round(client.Width/Scale),Height=(int)Math.Round(client.Height/Scale)};
            _store.Change(next.Normalize());
        }
    }
}

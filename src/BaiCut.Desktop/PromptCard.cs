using BaiCut.Core;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using VirtualKey = Windows.System.VirtualKey;

namespace BaiCut.Desktop;

internal sealed partial class RecorderWindow
{
    // Both surfaces use the same capture-excluded HWND, draft and microphone tap.
    // Editing a long document must not lay out every line on a render tick.
    private sealed partial class ScriptWindow
    {
        private readonly Grid _footer=new();
        private TextBlock? _footerLabel;
        private readonly Grid _card=new()
        {
            CornerRadius=new(12), RequestedTheme=ElementTheme.Dark,
            BorderThickness=new(.5), BorderBrush=Ink(0xffffff,38)
        };
        private readonly StackPanel _lines=new(){ Margin=new(17.5,25.5,17.5,9.5) };
        private readonly TextBlock[] _lineText=new TextBlock[3];
        private readonly TextBlock _notice=new()
        {
            FontSize=11, Height=19, Foreground=Ink(0xffffff,204), IsHitTestVisible=false,
            TextTrimming=TextTrimming.CharacterEllipsis, Visibility=Visibility.Collapsed
        };
        private DispatcherQueueTimer _autoLine=null!;
        private Button _up=null!,_down=null!,_auto=null!,_listen=null!,_pen=null!;
        private PromptCardLayout _layout;
        private PrompterScript _script=new("",16);
        private PrompterScript.Position? _savedLine;
        private bool _cardMode, _hover, _resumeVoice, _resumeMemo, _resumeTimed;
        private int _layoutVersion;

        private void BuildCard()
        {
            _footer.SizeChanged+=(_,_)=>{
                if(_footerLabel!=null)_footerLabel.Visibility=_footer.ActualWidth>=354?Visibility.Visible:Visibility.Collapsed;
            };
            Grid.SetRow(_footer,2);
            _root.Children.Add(_footer);
            _card.Visibility=Visibility.Collapsed;
            _page.Children.Add(_card);
            _autoLine=DispatcherQueue.CreateTimer();
            _autoLine.Tick+=(_,_) =>
            {
                if (!_cardMode || !IsShowing || _script.Index+1>=_script.Count)
                {
                    _autoLine.Stop();
                    UpdateCard(false);
                    return;
                }
                MoveCue(1);
            };
            var drag=new DragHandle{Background=Empty};
            _card.Children.Add(drag);
            AttachGrip(drag,false);
            _card.Children.Add(_lines);
            _lines.IsHitTestVisible=false;
            for(int n=0;n<3;n++)
            {
                var line=_lineText[n]=_owner.Label("",22,Ink(0xffffff),600);
                line.TextTrimming=TextTrimming.None;
                _lines.Children.Add(new Viewbox
                {
                    Child=line, HorizontalAlignment=HorizontalAlignment.Left,
                    Stretch=Stretch.Uniform, StretchDirection=StretchDirection.DownOnly
                });
            }
            _lines.Children.Add(_notice);

            var bar=new Grid{Height=26,VerticalAlignment=VerticalAlignment.Top,Margin=new(11,0,11,0)};
            _card.Children.Add(bar);
            var left=new StackPanel{Orientation=Orientation.Horizontal,Spacing=2,HorizontalAlignment=HorizontalAlignment.Left};
            var right=new StackPanel{Orientation=Orientation.Horizontal,Spacing=2,HorizontalAlignment=HorizontalAlignment.Right};
            bar.Children.Add(new Border
            {
                Width=26,Height=3,CornerRadius=new(2),Background=Ink(0xffffff,92),IsHitTestVisible=false
            });
            bar.Children.Add(left); bar.Children.Add(right);
            Button Tool(StackPanel panel,string icon,string name,Action click)
            {
                var b=_owner.Key(_owner.Icon(icon,Ink(0xffffff),14),24,24,name,click,Empty,Ink(0xffffff,35),6);
                panel.Children.Add(b);
                return b;
            }
            _up=Tool(left,"memo-up",Ui("上一行"),()=>MoveCue(-1));
            _down=Tool(left,"memo-down",Ui("下一行"),()=>MoveCue(1));
            _auto=Tool(left,"play",Ui("定速翻行"),ToggleTimed);
            _listen=Tool(right,"mic",Ui("开启语音跟行"),()=>{_autoLine.Stop();ToggleVoice();UpdateCard(false);});
            _pen=Tool(right,"memo-edit",Ui("编辑稿件"),EditCard);
            Tool(right,"close",Ui("收起提词器"),_owner.TogglePrompt);
            _card.PointerEntered+=(_,_)=>{_hover=true;ControlAlpha();};
            _card.PointerExited+=(_,_)=>{_hover=false;ControlAlpha();};
            _card.AddHandler(UIElement.PointerWheelChangedEvent,new PointerEventHandler((_,e)=>
            {
                int wheel=e.GetCurrentPoint(_card).Properties.MouseWheelDelta;
                if(wheel!=0)MoveCue(wheel>0?-1:1);
                e.Handled=true;
            }),true);
            _page.PreviewKeyDown+=(_,e)=>
            {
                if(!_cardMode || e.Handled)return;
                switch(e.Key)
                {
                    case VirtualKey.Up:MoveCue(-1);break;
                    case VirtualKey.Down:MoveCue(1);break;
                    case VirtualKey.Home:MoveCue(-_script.Count);break;
                    case VirtualKey.End:MoveCue(_script.Count);break;
                    case VirtualKey.Space:ToggleTimed();break;
                    default:return;
                }
                e.Handled=true;
            };
        }

        private void Footer()
        {
            _footer.Children.Clear();
            var ui=_owner;
            _footer.Children.Add(new Border{Height=.5,VerticalAlignment=VerticalAlignment.Top,
                Margin=new(14,0,14,0),Background=ui.Hairline});
            var left=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Left,
                VerticalAlignment=VerticalAlignment.Center,Margin=new(12,0,0,0),Spacing=4};
            var right=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,
                VerticalAlignment=VerticalAlignment.Center,Margin=new(0,0,13,0),Spacing=3};
            _footer.Children.Add(left);_footer.Children.Add(right);
            var group=new StackPanel{Orientation=Orientation.Horizontal,Spacing=1};
            var segment=new Border{Background=ui.Well,Padding=new(2),CornerRadius=new(8),Child=group};
            for(int n=1;n<=3;n++)
            {
                int count=n;
                bool selected=n==Draft.Lines;
                var fill=selected?ui.Surface:Empty;
                group.Children.Add(ui.Key(ui.Label(n.ToString(),12.5,selected?ui.TextInk:ui.Secondary,selected?660:510),
                    26,23,Ui("显示 ")+n+Ui(" 行"),()=>
                    {
                        _store.Change(Draft with {Lines=count});
                        Footer();
                    },fill,selected?fill:ui.Wash,6));
            }
            var settings=ui.Key(ui.Icon("memo-settings",ui.Secondary,16),26,26,Ui("提词设置"),()=>{});
            var menu=InterfaceMotion.Menu();
            var warn=new ToggleMenuFlyoutItem{Text=Ui("偏离稿件时提示"),IsChecked=Draft.WarnOffScript};
            warn.Click+=(_,_)=>_store.Change(Draft with{WarnOffScript=warn.IsChecked});
            menu.Items.Add(warn);
            var reset=new MenuFlyoutItem{Text=Ui("从第一句开始读"),IsEnabled=Draft.Text.Length>0};
            reset.Click+=(_,_)=>{_text.Select(0,0);_=BeginCard(true);};
            menu.Items.Add(reset);
            settings.Flyout=menu;
            left.Children.Add(settings);
            var lineLabel=ui.Label(Ui("显示行数"),12,ui.Secondary,540);
            _footerLabel=lineLabel;
            lineLabel.Visibility=_footer.ActualWidth>=354?Visibility.Visible:Visibility.Collapsed;
            left.Children.Add(lineLabel);
            left.Children.Add(segment);
            bool enabled=Draft.Text.Length>0;
            var caret=ui.Key(ui.Label(Ui("从光标处读"),12.5,ui.Accent,590),81,28,
                Ui("从光标处读  Ctrl+Shift+Enter"),()=>_=BeginCard(true),Empty,ui.Wash,7);
            caret.IsEnabled=enabled; caret.Opacity=enabled?1:.42;
            right.Children.Add(caret);
            var done=ui.Key(ui.Label(Ui("完成"),12.5,ui.Inverse,600),52,28,
                Ui("完成编辑并显示提词卡  Ctrl+Enter"),()=>_=BeginCard(false),ui.Accent,ui.Accent,8);
            done.IsEnabled=enabled;done.Opacity=enabled?1:.42;
            right.Children.Add(done);
        }

        private async Task BeginCard(bool useCaret)
        {
            if (_shutdown || !IsShowing || _cardMode) return;
            string text=_text.Text.ReplaceLineEndings("\r");
            if (string.IsNullOrWhiteSpace(text)){_text.Focus(FocusState.Programmatic);return;}
            int generation=++_layoutVersion;
            int? offset=useCaret?_text.SelectionStart:null;
            var layout=PromptCardLayout.Measure(Draft.Width,Draft.Font,Draft.Lines);
            try
            {
                var script=await Task.Run(()=>new PrompterScript(text,layout.Columns));
                if(_shutdown || !IsShowing || _cardMode || generation!=_layoutVersion || script.Count==0)return;
                script.Restore(_savedLine??new(0,""),offset);
                _layout=layout;
                _script=script;
                _scroll.Pause();
                _autoLine.Stop();
                StopSpeech();
                _voiceArmed=(_voiceArmed || _resumeVoice) && _owner._microphone;
                _resumeVoice=false;
                _cardMode=true;
                _savedLine=null;
                _startOffset=_readOffset=script.Offset;
                _root.Visibility=Visibility.Collapsed;
                _card.Visibility=Visibility.Visible;
                _card.Background=Ink(0x000000,(byte)Math.Round(Draft.Opacity*204));
                _store.Flush();
                UpdateCard(false);
                FitPage();
                SyncSpeech();
                if(_owner._motion)InterfaceMotion.Cue(_card);
            }
            catch(Exception){_owner.Toast(Ui("讲稿暂时无法分行，请检查文字。"));}
        }

        private void EditCard()
        {
            if (!_cardMode) return;
            _autoLine.Stop();
            _resumeTimed=false;
            _savedLine=_script.Bookmark;
            _resumeVoice=_voiceArmed;
            ManualScroll();
            _cardMode=false;
            _card.Visibility=Visibility.Collapsed;
            _root.Visibility=Visibility.Visible;
            FitPage();
            int offset=Math.Min(_script.Offset,_text.Text.Length);
            _text.Select(offset,0);
            _text.Focus(FocusState.Programmatic);
            DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low,()=>
            {
                if (_shutdown || !IsShowing || _cardMode || offset>_text.Text.Length) return;
                var bounds=_text.GetRectFromCharacterIndex(offset,false);
                _view.ChangeView(null,Math.Clamp(bounds.Y-_view.ViewportHeight*.3,0,_view.ScrollableHeight),null,true);
            });
        }

        private void FitPage()
        {
            var pos=AppWindow.Position;
            var work=Native.WorkArea(_handle);
            var dim=DesiredSize();
            int margin=Pixel(12);
            int w=Math.Min(dim.Width,Math.Max(1,work.Width-2*margin));
            int h=Math.Min(dim.Height,Math.Max(1,work.Height-2*margin));
            int x=Clamp(pos.X,work.Left+margin,work.Right-margin-w);
            int y=Clamp(pos.Y,work.Top+margin,work.Bottom-margin-h);
            if (Program.Inspect!=null){x=-4400;y=-2300;}
            AppWindow.MoveAndResize(new(x,y,w,h));
            Shape();
        }

        private void SyncReadingClock()
        {
            if(_owner.Phase==RecorderPhase.Paused)
            {
                if (_scroll.Running){_resumeMemo=true;_scroll.Pause();}
                if (_autoLine.IsRunning){_resumeTimed=true;_autoLine.Stop();UpdateCard(false);}
            }
            else if(_owner.Phase==RecorderPhase.Live)
            {
                if (_resumeMemo && !_cardMode && !_voiceArmed) _scroll.Play();
                if (_resumeTimed && _cardMode && !_voiceArmed){_autoLine.Start();UpdateCard(false);}
                _resumeTimed=_resumeMemo=false;
            }
        }

        private void ToggleTimed()
        {
            _resumeTimed=false;
            if (_autoLine.IsRunning) _autoLine.Stop();
            else
            {
                ManualScroll();
                if(_script.Count<2)return;
                if(_script.Index+1==_script.Count)_script.Seek(0);
                _autoLine.Interval=TimeSpan.FromSeconds(_layout.LineHeight/(Draft.Speed*Draft.Font*.85));
                _autoLine.Start();
            }
            UpdateCard(false);
        }

        private void MoveCue(int count)
        {
            if(!_cardMode)return;
            _script.CorrectLine(_script.Index+count);
            Interlocked.Increment(ref _epoch);
            UpdateCard(true);
        }

        private void ControlAlpha()
        {
            double amount=(_hover || !_hearing)?1:.45;
            _up.Opacity=_up.IsEnabled?amount:.28;
            _down.Opacity=_down.IsEnabled?amount:.28;
            _pen.Opacity=amount;
        }

        private void UpdateCard(bool animate)
        {
            if(!_cardMode || _shutdown)return;
            _readOffset=_script.Offset;
            _auto.IsEnabled=_script.Count>1;
            _up.IsEnabled=_script.Index>0;
            _down.IsEnabled=_script.Index+1<_script.Count;
            bool playing=_autoLine.IsRunning;
            string label=playing?Ui("暂停翻行"):Ui("定速翻行");
            if(AutomationProperties.GetName(_auto)!=label)
            {
                AutomationProperties.SetName(_auto,label);
                ToolTipService.SetToolTip(_auto,label);
                _auto.Content=_owner.Icon(playing?"pause":"play",Ink(0xffffff),14);
            }
            UpdateVoiceButton();
            int first=_script.VisibleStart(_layout.Rows);
            for (int n=0;n<3;n++)
            {
                var holder=(Viewbox)_lines.Children[n];
                holder.Visibility=n<_layout.Rows?Visibility.Visible:Visibility.Collapsed;
                if (n>=_layout.Rows)continue;
                holder.Width=_layout.Width-36;
                holder.Height=_layout.LineHeight;
                bool current=first+n==_script.Index;
                var row=_lineText[n];
                row.FontSize=Draft.Font;
                row.FontWeight=new Windows.UI.Text.FontWeight{Weight=current?(ushort)620:(ushort)400};
                row.Opacity=current?1:.68;
                string text=_script.TextAt(first+n);
                if (row.Text==text) continue;
                row.Text=text;
                if(animate && text.Length>0 && row.IsLoaded && _owner._motion)InterfaceMotion.Cue(row);
            }
            bool notice=_notice.Visibility==Visibility.Visible;
            _notice.Text=Draft.WarnOffScript && _script.OffScript ? Ui("未对上稿，可从附近一句接着读") : "";
            _notice.Visibility=_notice.Text.Length>0?Visibility.Visible:Visibility.Collapsed;
            if (notice!=(_notice.Visibility==Visibility.Visible) && IsShowing)FitPage();
        }

#if BAICUT_DIAGNOSTICS
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern int GetWindowRgn(nint hwnd, nint region);
        [System.Runtime.InteropServices.DllImport("gdi32.dll")]
        private static extern bool PtInRegion(nint region, int x, int y);

        private async Task VerifyEdges()
        {
            if(_outline is not { } outline || !Protected())throw new InvalidOperationException("Missing protected outline.");
            var face=outline.Bar;
            var region=face.Region();
            try
            {
                if(GetWindowRgn(_handle,region)==0 || !PtInRegion(region,(face.Left+face.Right)/2,(face.Top+face.Bottom)/2))
                    throw new InvalidOperationException("Missing native rounded region.");
                foreach (int x in new[]{face.Left,face.Right-1})
                foreach (int y in new[]{face.Top,face.Bottom-1})
                    if(PtInRegion(region,x,y))throw new InvalidOperationException("Window corner is still opaque.");
            }
            finally{PanelShape.DeleteObject(region);}
            var bitmap=new Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap();
            await bitmap.RenderAsync(_page);
            using var data=Windows.Storage.Streams.DataReader.FromBuffer(await bitmap.GetPixelsAsync());
            int w=bitmap.PixelWidth, h=bitmap.PixelHeight;
            byte[] pixels=new byte[w*h*4];
            data.ReadBytes(pixels);
            foreach(int x in new[]{0,w-1})
            foreach(int y in new[]{0,h-1})
                if(pixels[4*(y*w+x)+3]!=0)throw new InvalidOperationException("XAML corner has residual alpha.");
            if(Math.Abs(w-(face.Right-face.Left))>1 || Math.Abs(h-(face.Bottom-face.Top))>1)
                throw new InvalidOperationException("XAML and native outline dimensions disagree.");
        }

        private async Task CheckReadingCard(string folder)
        {
            var initial=Draft;
            _text.Text="镜头缓缓推进。\r把最重要的一句说慢一点。\r留两秒，等观众看清画面。\r然后再切到下一个窗口。";
            _text.Select(_text.Text.IndexOf("把最",StringComparison.Ordinal),0);
            await BeginCard(true);
            await Task.Delay(200);
            if(!_cardMode || _script.Index!=1 || !Protected() || _layout.Rows!=3)
                throw new InvalidOperationException("Card did not start at the caret.");
            await Inspection.SaveAsync(_page,folder,"cue-card");
            await VerifyEdges();
            Program.Trace($"Reading card {_page.ActualWidth} x {_page.ActualHeight}, region {_outline?.Bar}.");
            MarkTakeStart();
            MoveCue(1);
            RestartReading();
            if(_script.Index!=1)throw new InvalidOperationException("Retake bookmark lost.");
            EditCard();
            _text.Text="先说结论。\r"+_text.Text;
            _store.Change(Draft with {Lines=1,Opacity=.55});
            await BeginCard(false);
            await Task.Delay(100);
            if(_script.Index!=2 || _layout.Rows!=1 || !_script.TextAt(2).StartsWith("把最"))
                throw new InvalidOperationException("Cue lost while editing.");
            await Inspection.SaveAsync(_page,folder,"cue-one");
            await VerifyEdges();
            EditCard();
            _store.Change(Draft with {Lines=2});
            _text.Select(0,0);
            await BeginCard(true);
            if(_script.Index!=0 || _layout.Rows!=2)throw new InvalidOperationException("Explicit caret did not win.");
            ToggleTimed();
            if(!_autoLine.IsRunning)throw new InvalidOperationException("Missing cue timer.");
            EditCard();
            if(_autoLine.IsRunning)throw new InvalidOperationException("Cue timer still running.");
            _text.Text=initial.Text;
            _store.Change(initial);
            Style();
            await Task.Delay(120);
            await VerifyEdges();
            Program.Trace("Rounded prompter edges verified on the editor and both card heights.");
            Program.Trace($"Card edit, 1/2/3 rows, caret, bookmark, timer, retake passed. Memo {_page.ActualWidth} x {_page.ActualHeight}, region {_outline?.Bar}.");
        }
#endif

        internal void MarkTakeStart()
        {
            _startOffset=_cardMode?_script.Offset:_readOffset;
        }
    }
}

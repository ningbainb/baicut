using System.Runtime.InteropServices.WindowsRuntime;
using BaiCut.Core;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;
using Windows.ApplicationModel.DataTransfer;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private sealed partial class CreationBoard
    {
        private readonly Grid _field=new(){Background=ColorOf(0xF6F7F9)};
        private readonly Canvas _plane=new();
        private readonly CompositeTransform _transform=new();
        private readonly Image _dots=new(){IsHitTestVisible=false,Stretch=Stretch.Fill};
        private readonly Grid _blank=new();
        private readonly TextBlock _percent=ClockText("100%",12,Text,570);
        private readonly Dictionary<Guid,Grid> _cards=[];
        private readonly HashSet<Guid> _stale=[];
        private Guid? _selected,_focused;
        private BoardMedia? _dragMedia;
        private bool _hand,_queued,_resize,_moved;
        private uint? _drag;
        private Point _down;
        private BoardView _before;
        private BoardNode? _held;
        private BoardNode? Node(Guid? id)=>id.HasValue?_page.Nodes.FirstOrDefault(n=>n.Id==id):null;
        private static double Height(BoardNode node)=>node.Part==null?124:node.Width*.545+38;
        private static Border Surface(UIElement body,double radius=11,double padding=4)
        {
            var box=Tile(Raised,radius);
            box.Child=body;box.Padding=new(padding);box.BorderBrush=ColorOf(Faint);box.BorderThickness=new(1);
            box.Shadow=new ThemeShadow();box.Translation=new(0,0,6);
            return box;
        }

        private void BuildCanvas()
        {
            Put(_desk,_field);
            Put(_field,_dots);
            Put(_field,_plane);_plane.RenderTransform=_transform;
            Put(_field,_blank);_blank.HorizontalAlignment=HorizontalAlignment.Center;_blank.VerticalAlignment=VerticalAlignment.Center;
            var help=Put(_blank,Rail(11,true));
            var badge=Mark("media",34,Sub);badge.HorizontalAlignment=HorizontalAlignment.Center;help.Children.Add(badge);
            var label=Copy(Ui("把今天的素材放到这里"),17,Text,650);label.HorizontalAlignment=HorizontalAlignment.Center;help.Children.Add(label);
            var actions=Rail(8);
            actions.Children.Add(Labeled("plus",Ui("导入素材"),Ui("导入本机视频、图片或声音"),()=>_=PickFiles(),108,33,White,Blue));
            actions.Children.Add(Labeled("\uE714",Ui("开始录制"),Ui("录完存入当前项目"),e.StartRecorder,108,33,Text,Raised));
            help.Children.Add(actions);
            _field.SizeChanged+=(_,_)=>Queue(true);
            _field.PointerPressed+=Down;
            _field.PointerMoved+=MovePointer;
            _field.PointerReleased+=Up;
            _field.PointerCanceled+=CancelGesture;
            _field.PointerCaptureLost+=CancelGesture;
            _field.PointerWheelChanged+=(_,a)=>
            {
                if(_drag!=null||_focused!=null||Busy)return;
                var p=a.GetCurrentPoint(_field);int d=p.Properties.MouseWheelDelta;
                if(p.Properties.IsHorizontalMouseWheel||KeyIsDown(Windows.System.VirtualKey.Shift))
                    _view=_view with{X=_view.X+d*.45};
                else _view=_view.ZoomAt(p.Position.X,p.Position.Y,Math.Pow(1.11,d/120d));
                ApplyView();Change(_page,false);a.Handled=true;
            };
            var left=Put(_desk,Rail(12));
            left.VerticalAlignment=VerticalAlignment.Top;left.HorizontalAlignment=HorizontalAlignment.Left;left.Margin=new(17,16,0,0);
            _openShelf=Labeled("folder",Ui("项目素材"),Ui("展开项目素材"),()=>Drawer(true),102,36,Text,Raised,17,13);
            _openShelf.Visibility=Visibility.Collapsed;left.Children.Add(_openShelf);
            var tools=Rail(2);
            Button pick=null!,hand=null!;
            pick=Glyph("pointer",Ui("选择和移动卡片"),()=>Mode(false),17,32,AccentBlue,Tint);
            hand=Glyph("hand",Ui("拖动画布"),()=>Mode(true),18,32);
            void Mode(bool state)
            {
                _hand=state;
                pick.Background=ColorOf(state?Raised:Tint);
                hand.Background=ColorOf(state?Tint:Raised);
            }
            tools.Children.Add(pick);tools.Children.Add(hand);
            tools.Children.Add(Glyph("plus",Ui("导入素材"),()=>_=PickFiles(),17,32));
            tools.Children.Add(Glyph("titles",Ui("新建便签"),()=>_=Note(null),17,32));
            tools.Children.Add(Glyph("sparkle",Ui("补镜与素材来源"),()=>_=Sources(),17,32));
            left.Children.Add(Surface(tools,10,3));
            var zoom=Rail(1);
            zoom.Children.Add(Glyph("minus",Ui("缩小"),()=>Zoom(.8),16,29));
            zoom.Children.Add(ActionKey(_percent,Ui("适合窗口   0"),Fit,53,28));
            zoom.Children.Add(Glyph("plus",Ui("放大"),()=>Zoom(1.25),16,29));
            var panel=Put(_desk,Surface(zoom,9,2));
            panel.HorizontalAlignment=HorizontalAlignment.Right;panel.VerticalAlignment=VerticalAlignment.Top;panel.Margin=new(0,18,16,0);
            var record=Put(_desk,Surface(Labeled("\uE714",Ui("开始录制"),Ui("打开录制条，录完自动存入本项目"),e.StartRecorder,104,32,AccentBlue),13,3));
            record.HorizontalAlignment=HorizontalAlignment.Center;record.VerticalAlignment=VerticalAlignment.Bottom;record.Margin=new(0,0,0,16);
            _record=record;
            ApplyView();
        }

        private Border _record=null!;
        private void Queue(bool resize=false)
        {
            _resize|=resize;
            if(_queued)return;_queued=true;
            _dispatcher.TryEnqueue(DispatcherQueuePriority.Normal,()=>
            {
                _queued=false;
                if(!Alive||_expanded)return;
                if(_resize)
                {
                    _resize=false;double w=_field.ActualWidth,h=_field.ActualHeight;
                    if(w<1||h<1)return;
                    _field.Clip=new RectangleGeometry{Rect=new(0,0,w,h)};
                    int width=(int)Math.Clamp(w/2,1,1536),height=(int)Math.Clamp(h/2,1,960);
                    var pixels=new WriteableBitmap(width,height);
                    using var stream=pixels.PixelBuffer.AsStream();
                    var row=new byte[width*4];
                    for(int i=5;i<width;i+=9)
                    {
                        int k=i*4;row[k]=62;row[k+1]=51;row[k+2]=41;row[k+3]=(byte)(e._dark?80:66);
                    }
                    for(int j=6;j<height;j+=9){stream.Position=(long)j*row.Length;stream.Write(row);}
                    pixels.Invalidate();_dots.Source=pixels;
                }
                Cull();
            });
        }

        private int _lastPercent=100;
        private void ApplyView()
        {
            _transform.ScaleX=_transform.ScaleY=_view.Zoom;
            _transform.TranslateX=_view.X;_transform.TranslateY=_view.Y;
            if(_lastPercent!=(int)Math.Round(_view.Zoom*100)){_lastPercent=(int)Math.Round(_view.Zoom*100);_percent.Text=_lastPercent+"%";}
            Queue();
        }

        private void Zoom(double amount)
        {
            _view=_view.ZoomAt(_field.ActualWidth/2,_field.ActualHeight/2,amount);ApplyView();Change(_page,false);
        }

        private void Fit()
        {
            if(_page.Nodes.Length==0)_view=new(0,0,1);
            else
            {
                double x=_page.Nodes.Min(n=>n.X),y=_page.Nodes.Min(n=>n.Y);
                double w=_page.Nodes.Max(n=>n.X+n.Width)-x,h=_page.Nodes.Max(n=>n.Y+Height(n))-y;
                double z=Math.Clamp(Math.Min((_field.ActualWidth-80)/w,(_field.ActualHeight-150)/h),BoardView.Min,1.35);
                _view=new((_field.ActualWidth-w*z)*.5-x*z,(_field.ActualHeight-h*z)*.5-y*z,z);
            }
            ApplyView();Change(_page,false);
        }

        private void Seed()
        {
            var assets=_existing.Where(m=>m.Kind==BoardKind.Video).Take(6).ToArray();
            if(assets.Length==0)return;
            var list=assets.Select((m,i)=>new BoardNode(Guid.NewGuid(),42+i%3*265,93+i/3*198,240,
                new(m,0,m.Duration),m.Title)).ToArray();
            if(list.Length==1)list[0]=list[0] with{Width=423,X=83,Y=104};
            Change(_page with{Nodes=list},false);
        }

        private void AddNodes(IEnumerable<BoardMedia> batch,Point? drop=null)
        {
            if(_focused!=null)Unfocus();
            double x=drop?.X??Math.Max(24,(_field.ActualWidth-275)*.45);
            double y=drop?.Y??Math.Max(86,(_field.ActualHeight-184)*.43);
            var list=_page.Nodes.ToList();
            int i=0;
            foreach(var item in batch)
            {
                if(list.Count==5000){e.Notify(Ui("创作板最多放置 5000 张卡片。"));break;}
                double left=_view.WorldX(x)+i%3*270,top=_view.WorldY(y)+i/3*204;
                if(drop==null&&i==0)
                    for(int n=0;n<10&&list.Any(o=>Math.Abs(o.X-left)<20&&Math.Abs(o.Y-top)<20);n++){left+=27;top+=32;}
                list.Add(new(Guid.NewGuid(),left,top,248,new BoardPart(item,0,item.Duration),item.Title));i++;
            }
            if(i==0)return;
            Change(_page with{Nodes=list.ToArray()});
            _selected=list[^1].Id;if(i>1)Fit();
            ResetCards();
        }

        private void ResetCards()
        {
            _cards.Clear();_plane.Children.Clear();Queue();
        }

        private void Cull()
        {
            if(!Alive||_expanded||_field.ActualWidth<=0)return;
            bool empty=_page.Nodes.Length==0;
            _blank.Visibility=empty?Visibility.Visible:Visibility.Collapsed;
            _record.Visibility=empty||_focused!=null?Visibility.Collapsed:Visibility.Visible;
            _stale.Clear();foreach(var id in _cards.Keys)_stale.Add(id);
            foreach(var n in _page.Nodes)
            {
                if(n.Id!=_held?.Id&&!_view.Visible(n.X,n.Y,n.Width,Height(n),_field.ActualWidth,_field.ActualHeight,92))continue;
                _stale.Remove(n.Id);
                if(!_cards.TryGetValue(n.Id,out var card))
                {
                    card=Card(n);_cards.Add(n.Id,card);
                    Pin(_plane,card,n.X,n.Y);
                }
                PaintCard(n.Id,card);
            }
            foreach(var id in _stale){_plane.Children.Remove(_cards[id]);_cards.Remove(id);}
        }

        private void PaintCard(Guid id,Grid card)
        {
            bool focus=id==_selected;
            if(card.Tag is bool old&&old==focus)return;
            card.BorderBrush=ColorOf(focus?AccentBlue:Faint);
            card.Tag=focus;Canvas.SetZIndex(card,focus?2:0);
        }

        private Grid Card(BoardNode n)
        {
            var card=Matrix(rows:[-1,33]);card.Width=n.Width;card.Height=Height(n);
            card.Background=n.Part!=null?ColorOf(Raised):ColorOf(e._dark?0x39332Au:0xFFFAF0u);
            card.CornerRadius=new(10);card.BorderThickness=new(1.45);
            card.Shadow=new ThemeShadow();card.Translation=new(0,0,5);
            card.IsHitTestVisible=false;
            var footer=Put(card,Matrix([-1,0]),0,1);footer.Margin=new(11,0,10,0);
            if(n.Part is {} part)
            {
                var media=part.Media;
                Put(card,Thumbnail(media,part.In!=0||part.Out!=media.Duration?Stamp(part.Out-part.In):null,part.In,n.Width>=320?720:320));
                Put(footer,Copy(n.Text,13,Text,610));
                int shot=_shots.Length==0||!_known.TryGetValue(media.Path,out var src)?-1:
                    Array.FindIndex(_shots,s=>e.Edit.Clips[s.First].SourceId==src.Id);
                Put(footer,Copy(shot<0?Stamp(part.Out-part.In):UiF($"镜头 {shot+1:00}"),11,Sub),1);
            }
            else
            {
                var note=Put(card,Copy(n.Text,14,Text,510));note.Margin=new(13,10,12,2);
                note.TextWrapping=TextWrapping.Wrap;note.MaxLines=3;
                Put(footer,Copy(Ui("创作便签"),11.5,Sub));
            }
            return card;
        }

        private void Down(object sender,PointerRoutedEventArgs a)
        {
            if(_drag!=null||Busy||_focused!=null)return;
            var p=a.GetCurrentPoint(_field);
            if(!p.Properties.IsLeftButtonPressed&&!p.Properties.IsMiddleButtonPressed&&!p.Properties.IsRightButtonPressed)return;
            _down=p.Position;_before=_view;_moved=false;
            double x=_view.WorldX(_down.X),y=_view.WorldY(_down.Y);
            bool Hit(BoardNode node)=>x>=node.X&&x<node.X+node.Width&&y>=node.Y&&y<node.Y+Height(node);
            var selected=Node(_selected);
            _held=_hand||p.Properties.IsMiddleButtonPressed?null:selected!=null&&Hit(selected)?selected:_page.Nodes.LastOrDefault(Hit);
            _selected=_held?.Id;Queue();
            a.Handled=true;
            if(p.Properties.IsRightButtonPressed)
            {
                var node=_held;_held=null;
                var fly=InterfaceMotion.Menu();
                void Add(string title,Action action)
                {
                    var entry=new MenuFlyoutItem{Text=title};entry.Click+=(_,_)=>{fly.Hide();action();};fly.Items.Add(entry);
                }
                if(node!=null)
                {
                    Add(node.Part==null?Ui("编辑便签"):Ui("打开选段"),()=>OpenNode(node));
                    if(node.Part!=null)
                    {
                        Add(Ui("复制卡片"),()=>Duplicate(node));
                        Add(Ui("查看原文件"),()=>RevealFile(node.Part.Media));
                    }
                    Add(Ui("从板上移除"),()=>RemoveNode(node.Id));
                }
                else {Add(Ui("添加便签"),()=>_=Note(null));Add(Ui("导入素材"),()=>_=PickFiles());Add(Ui("适合窗口"),Fit);}
                fly.ShowAt(_field,_down);return;
            }
            if(_field.CapturePointer(a.Pointer))_drag=p.PointerId;else _held=null;
        }

        private void MovePointer(object sender,PointerRoutedEventArgs a)
        {
            if(_drag!=a.Pointer.PointerId)return;
            var p=a.GetCurrentPoint(_field);double dx=p.Position.X-_down.X,dy=p.Position.Y-_down.Y;
            if(!_moved&&dx*dx+dy*dy<12)return;
            _moved=true;a.Handled=true;
            if(_held!=null&&_cards.TryGetValue(_held.Id,out var card))
            {
                card.Translation=new((float)(dx/_view.Zoom),(float)(dy/_view.Zoom),5);
            }
            else
            {
                _view=_before with{X=_before.X+dx,Y=_before.Y+dy};
                ApplyView();
            }
        }

        private void Up(object sender,PointerRoutedEventArgs a)
        {
            if(_drag!=a.Pointer.PointerId)return;
            MovePointer(sender,a);
            var node=_held;_held=null;_drag=null;
            _field.ReleasePointerCapture(a.Pointer);a.Handled=true;
            if(node==null){if(_moved)Change(_page,false);return;}
            if(!_moved){if(!Busy)OpenNode(node);return;}
            var p=a.GetCurrentPoint(_field).Position;
            var next=node with{X=node.X+(p.X-_down.X)/_view.Zoom,Y=node.Y+(p.Y-_down.Y)/_view.Zoom};
            if(_cards.TryGetValue(node.Id,out var card))
            {
                Canvas.SetLeft(card,next.X);Canvas.SetTop(card,next.Y);card.Translation=new(0,0,5);
            }
            Change(_page with{Nodes=_page.Nodes.Select(n=>n.Id==node.Id?next:n).ToArray()});
            Queue();
        }

        private void CancelGesture(object sender,PointerRoutedEventArgs args)
        {
            if(_drag!=args.Pointer.PointerId)return;
            if(_held!=null&&_cards.TryGetValue(_held.Id,out var card))card.Translation=new(0,0,5);
            _held=null;_drag=null;_view=_before;ApplyView();
        }

        private void OpenNode(BoardNode n)
        {
            if(n.Part==null)_=Note(n);else _=FocusPart(n);
        }

        private void Duplicate(BoardNode node)
        {
            if(_page.Nodes.Length>=5000)return;
            var copy=node with{Id=Guid.NewGuid(),X=node.X+34,Y=node.Y+37};
            Change(_page with{Nodes=[.._page.Nodes,copy]});_selected=copy.Id;Queue();
        }
        private void RemoveNode(Guid? id)
        {
            if(id==null||Busy)return;
            if(_focused==id)Unfocus();
            Change(_page with{Nodes=_page.Nodes.Where(n=>n.Id!=id).ToArray()});_selected=null;Queue();
            e.Notify(Ui("已从板上移除，原素材仍在。  Ctrl+Z 撤销"));
        }

        private async Task<string?> Ask(string title,string value,int length,bool lines=false)
        {
            if(e._dialog||!Alive)return null;
            var input=new TextBox{Width=348,AcceptsReturn=lines,TextWrapping=TextWrapping.Wrap,MaxLength=length,
                MinHeight=lines?103:33,MaxHeight=230,Text=value[..Math.Min(length,value.Length)],FontFamily=InterfaceStyle.TextFace};
            e._dialog=true;
            try
            {
                var dlg=new ContentDialog{Title=title,Content=input,XamlRoot=Root.XamlRoot,PrimaryButtonText=Ui("完成"),
                    CloseButtonText=Ui("取消"),DefaultButton=lines?ContentDialogButton.None:ContentDialogButton.Primary};
                return await e.ShowSheet(dlg)==ContentDialogResult.Primary?input.Text.Trim():null;
            }
            finally{e._dialog=false;}
        }

        private async Task Note(BoardNode? old,string? paste=null)
        {
            if(Busy)return;
            if(_expanded)Expand(false);
            string? text=paste??await Ask(Ui("创作便签"),old?.Text??"",4096,true);
            if(string.IsNullOrWhiteSpace(text)||!Alive)return;
            if(old==null&&_page.Nodes.Length>=5000)return;
            var note=old??new BoardNode(Guid.NewGuid(),_view.WorldX(_field.ActualWidth*.31),
                _view.WorldY(_field.ActualHeight*.45),234,null,"");
            note=note with{Text=text[..Math.Min(text.Length,4096)]};
            Change(_page with{Nodes=[.._page.Nodes.Where(n=>n.Id!=note.Id),note]});
            _selected=note.Id;ResetCards();
        }
    }
}

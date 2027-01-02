using System.Runtime.InteropServices.WindowsRuntime;
using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    // Each layer has a small, premultiplied backing store and a compositor
    // transform. No bitmap allocation, layout pass or media restart per tick.
    private sealed class TitleStage
    {
        private readonly record struct Sprite(Image Visual,CompositeTransform Pose,RectangleGeometry Mask,int W,int H);
        private readonly List<Sprite> _sprites=[];
        private TitleArt _art;
        private readonly int _target;
        internal Canvas Plane {get;}=new();
        internal TitleStage(TitleArt art,int target)
        {
            _art=art;_target=target;Plane.Tag=this;
        }

        private void Attach(TitleNode node,CaptionFrame px)
        {
            var bitmap=new WriteableBitmap(px.Box.Width,px.Box.Height);
            using(var stream=bitmap.PixelBuffer.AsStream())stream.Write(px.Bgra);
            bitmap.Invalidate();
            var transform=new CompositeTransform{CenterX=0,CenterY=0};
            var mask=new RectangleGeometry{Rect=new(0,0,px.Box.Width,px.Box.Height)};
            var image=new Image{Source=bitmap,Stretch=Stretch.Fill,Width=px.Box.Width,Height=px.Box.Height,
                RenderTransform=transform,Clip=mask};
            _sprites.Add(new(image,transform,mask,px.Box.Width,px.Box.Height));
            Plane.Children.Add(image);
        }
        private CaptureSize Resolution(double ratio)=>TitlePixels.Resolution(_art,_target,
            (int)Math.Clamp(_target/ratio,4,1920));
        internal void Load(double ratio)
        {
            var r=Resolution(ratio);
            foreach(var n in _art.Layers)Attach(n,TitlePixels.Render(n,r.Width,r.Height));
        }
        internal async Task LoadAsync(double ratio)
        {
            var r=Resolution(ratio);var art=_art;
            var images=await Task.Run(()=>art.Layers.Select(n=>TitlePixels.Render(n,r.Width,r.Height)).ToArray());
            if(_art!=art)return;
            for(int i=0;i<images.Length;i++)Attach(art.Layers[i],images[i]);
        }
        internal void Replace(TitleArt art,double ratio)
        {
            if(art==_art)return;
            var previous=_art;_art=art;
            if(previous.Layers.Count!=art.Layers.Count||_sprites.Count!=art.Layers.Count)
            {
                Plane.Children.Clear();_sprites.Clear();Load(ratio);return;
            }
            var r=Resolution(ratio);
            for(int i=0;i<art.Layers.Count;i++)
            {
                var prior=previous.Layers[i];var n=art.Layers[i];
                if(ReferenceEquals(prior,n)||prior==n with{X=prior.X,Y=prior.Y,Angle=prior.Angle,Opacity=prior.Opacity,
                    Delay=prior.Delay,Entrance=prior.Entrance,Exit=prior.Exit,Enter=prior.Enter,Loop=prior.Loop,Until=prior.Until})continue;
                var old=_sprites[i];
                Plane.Children.Remove(old.Visual);_sprites.RemoveAt(i);
                Attach(n,TitlePixels.Render(n,r.Width,r.Height));
                var last=_sprites[^1];
                _sprites.RemoveAt(_sprites.Count-1);_sprites.Insert(i,last);
                Plane.Children.Remove(last.Visual);Plane.Children.Insert(i,last.Visual);
            }
        }
        internal void Show(double width,double height,double time,double duration,bool still=false)
        {
            if(width<=0||height<=0)return;
            if(!double.IsFinite(Plane.Width)||Plane.Width!=width)Plane.Width=width;
            if(Plane.Height!=height)Plane.Height=height;
            for(int i=0;i<_sprites.Count;i++)
            {
                var sprite=_sprites[i];var n=_art.Layers[i];
                var p=still?new TitlePose(n.X,n.Y,n.Width,n.Height,n.Opacity,n.Angle,1):n.Pose(time,duration);
                var element=sprite.Visual;
                if(p.Alpha<=0||p.Reveal<=0){element.Opacity=0;continue;}
                double w=p.W*width,h=p.H*height;
                var transform=sprite.Pose;
                double sin=Math.Sin(p.Angle*Math.PI/180),cos=Math.Cos(p.Angle*Math.PI/180);
                transform.ScaleX=w/sprite.W;transform.ScaleY=h/sprite.H;
                transform.Rotation=p.Angle;
                transform.TranslateX=p.X*width-.5*(cos*w-sin*h);
                transform.TranslateY=p.Y*height-.5*(sin*w+cos*h);
                if(Math.Abs(sprite.Mask.Rect.Width-sprite.W*p.Reveal)>.001)
                    sprite.Mask.Rect=new Rect(0,0,sprite.W*p.Reveal,sprite.H);
                element.Opacity=p.Alpha;
            }
        }
    }

    private void PresentArt(Border view,LayerClip item)
    {
        var art=item.Card!.Art!;
        if(view.Child?.GetValue(FrameworkElement.TagProperty) is not TitleStage stage)
        {
            stage=new(art,(int)Math.Clamp(view.Width*(_root.XamlRoot?.RasterizationScale??1)*1.15,180,1920));
            stage.Load(view.Width/Math.Max(1,view.Height));
            view.Child=stage.Plane;
            if(art.Sticker)stage.Plane.Background=ColorOf(0x00000000,0);
        }
        stage.Show(view.Width,view.Height,(DisplayTime-item.Start+item.Offset)/90000d,(item.Length+item.Offset)/90000d);
    }

    private void ArtToolbar(LayerClip item,Border view)
    {
        var art=item.Card!.Art!;
        var buttons=Rail(2);
        var toolbar=_toolbar=Tile(Chrome,9);
        toolbar.Width=110;toolbar.Height=30;toolbar.Child=buttons;toolbar.Padding=new Thickness(5,2,5,2);
        toolbar.BorderBrush=ColorOf(Faint);toolbar.BorderThickness=new Thickness(.7);
        toolbar.Translation=new(0,0,8);toolbar.Shadow=new ThemeShadow();
        _editPlane.Children.Add(toolbar);PlaceToolbar(view);
        buttons.Children.Add(Glyph("\uE70F",Ui("编辑标题图层"),()=>_=Workshop(item.Card,item),12,23,Sub));
        buttons.Children.Add(Glyph("\uE74E",Ui("存入我的模板"),()=>_=SaveSelection([item]),12,23,Sub));
        buttons.Children.Add(Glyph("\uE8C8",Ui("复制动效"),()=>_=PlaceTitle(TitlePackage.From(item.Card),false,item.Start),12,23,Sub));
        buttons.Children.Add(Glyph("trash",Ui("删除动效"),DeleteFocused,12,23,Sub));
        if(art.Layers.Count!=1||art.Layers[0] is not {Kind:TitleShape.Arrow} arrow||arrow.Angle!=0)return;
        double left=Canvas.GetLeft(view),top=Canvas.GetTop(view);
        double w=view.Width*arrow.Width,h=view.Height*arrow.Height;
        double x=left+view.Width*arrow.X-w*.5,y=top+view.Height*arrow.Y-h*.5;
        var a=new Point(x+w*arrow.StartX,y+h*arrow.StartY);var b=new Point(x+w*arrow.EndX,y+h*arrow.EndY);
        var d=Math.Max(1,Math.Sqrt(Math.Pow(a.X-b.X,2)+Math.Pow(a.Y-b.Y,2)));
        var nx=(a.Y-b.Y)/d;var ny=(b.X-a.X)/d;var span=Math.Max(2,Math.Min(w,h)*.5);
        var mid=new Point((a.X+b.X)*.5,(a.Y+b.Y)*.5);
        Point[] handles=[a,b,new(mid.X+nx*span*arrow.Bend,mid.Y+ny*span*arrow.Bend)];
        for(int i=0;i<handles.Length;i++)
        {
            int slot=i;
            var dot=Tile(i==2?Blue:White,8);dot.Width=dot.Height=14;
            dot.BorderBrush=ColorOf(i==2?White:Blue);dot.BorderThickness=new Thickness(2);
            ToolTipService.SetToolTip(dot,i==2?Ui("拖动改变弧度"):i==0?Ui("移动起点"):Ui("移动箭头"));
            Canvas.SetLeft(dot,handles[i].X-7);Canvas.SetTop(dot,handles[i].Y-7);_editPlane.Children.Add(dot);
            uint? id=null;var next=arrow;
            dot.PointerPressed+=(_,e)=>
            {
                if(!e.GetCurrentPoint(_editPlane).Properties.IsLeftButtonPressed||!dot.CapturePointer(e.Pointer))return;
                id=e.Pointer.PointerId;e.Handled=true;
            };
            dot.PointerMoved+=(_,e)=>
            {
                if(id!=e.Pointer.PointerId)return;
                var p=e.GetCurrentPoint(_editPlane).Position;
                double u=Math.Clamp((p.X-x)/w,.025,.975),v=Math.Clamp((p.Y-y)/h,.025,.975);
                double bend=Math.Clamp(((p.X-mid.X)*nx+(p.Y-mid.Y)*ny)/span,-1,1);
                next=slot switch{0=>arrow with{StartX=u,StartY=v},1=>arrow with{EndX=u,EndY=v},_=>arrow with{Bend=bend}};
                Canvas.SetLeft(dot,(slot==2?mid.X+nx*bend*span:x+w*u)-7);
                Canvas.SetTop(dot,(slot==2?mid.Y+ny*bend*span:y+h*v)-7);
                if(view.Child is Canvas{Tag:TitleStage stage})
                {
                    stage.Replace(art.Replace(0,next),view.Width/view.Height);
                    stage.Show(view.Width,view.Height,art.Poster,art.Seconds,true);
                }
                e.Handled=true;
            };
            dot.PointerReleased+=(_,e)=>
            {
                if(id!=e.Pointer.PointerId)return;
                id=null;dot.ReleasePointerCapture(e.Pointer);e.Handled=true;
                if(next!=arrow)Modify(item with{Card=item.Card with{Art=art.Replace(0,next)}});
            };
            dot.PointerCaptureLost+=(_,_)=>{if(id!=null){id=null;_cardState=null;PaintCards(true);}};
        }
    }
}

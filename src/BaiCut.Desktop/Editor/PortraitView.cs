using System.Numerics;
using BaiCut.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using VectorPath=Microsoft.UI.Xaml.Shapes.Path;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    // Only the framing dialog and the OS thumbnail fallback need a XAML path.
    // The normal playback, exact seek and export routes all use Overlay.hlsl.
    private static PathGeometry AperturePath(double w,double h,double radius)
    {
        double limit=Math.Min(w,h)*.5,r=Math.Clamp(radius,0,limit);
        double capsule=Math.Clamp((r/Math.Max(1,limit)-.85)/.15,0,1);
        double e=Math.Min(r*1.5,limit)*(1-capsule)+r*capsule;
        double exponent=.625+.375*capsule;
        var shape=new PathGeometry();
        var figure=new PathFigure{IsClosed=true,IsFilled=true,StartPoint=new(e,0)};
        var contour=new PolyLineSegment();
        static double Pow(double v,double p)=>Math.Abs(v)<.000001?0:Math.CopySign(Math.Pow(Math.Abs(v),p),v);
        for(int i=0;i<4;i++)
        {
            int steps=e<.01?1:Math.Clamp((int)Math.Ceiling(Math.Sqrt(e)*2),5,36);
            for(int j=0;j<=steps;j++)
            {
                double a=(i-1+(double)j/steps)*Math.PI*.5;
                double x=i<2?w-e:e,y=i is 0 or 3?e:h-e;
                contour.Points.Add(new(x+e*Pow(Math.Cos(a),exponent),y+e*Pow(Math.Sin(a),exponent)));
            }
        }
        figure.Segments.Add(contour);shape.Figures.Add(figure);
        return shape;
    }

    private sealed class PortraitView
    {
        public readonly Canvas Visual=new(){IsHitTestVisible=false};
        private readonly Grid _shade=new();
        private readonly VectorPath _rim=new(){Fill=new SolidColorBrush(Paint(White))};
        private readonly VectorPath _photo=new();
        private readonly MatrixTransform _focus=new();
        private Microsoft.UI.Composition.SpriteVisual? _sprite;
        private Microsoft.UI.Composition.DropShadow? _shadow;
        private (double W,double H,double Radius,double Border) _mask;

        public void Picture(ImageSource bitmap)=>((ImageBrush)_photo.Fill).ImageSource=bitmap;

        public PortraitView(ImageSource bitmap)
        {
            _photo.Fill=new ImageBrush {ImageSource=bitmap,Stretch=Stretch.Fill,RelativeTransform=_focus};
            Visual.Children.Add(_shade);Visual.Children.Add(_rim);Visual.Children.Add(_photo);
            Visual.Loaded+=(_,_)=>Shadow();
        }

        private double _blur,_offset,_opacity;
        private void Shadow()
        {
            if(!Visual.IsLoaded)return;
            if(_opacity<=0&&_sprite==null)return;
            if(_sprite==null)
            {
                var compositor=ElementCompositionPreview.GetElementVisual(_shade).Compositor;
                _sprite=compositor.CreateSpriteVisual();
                _shadow=compositor.CreateDropShadow();
                _shadow.Color=Windows.UI.Color.FromArgb(255,0,0,0);
                _sprite.Shadow=_shadow;
                ElementCompositionPreview.SetElementChildVisual(_shade,_sprite);
            }
            _sprite.Size=new Vector2((float)_shade.Width,(float)_shade.Height);
            _shadow!.Mask=(_mask.Border>0?_rim:_photo).GetAlphaMask();
            _shadow.Opacity=(float)_opacity;
            _shadow.Offset=new Vector3(0,(float)_offset,0);
            _shadow.BlurRadius=(float)Math.Clamp(_blur*1.65,0,250);
        }

        public void Draw(in PortraitFrame f)
        {
            var next=(f.Width,f.Height,f.Radius,f.Border);
            bool changed=_mask!=next;
            if(changed)
            {
                _mask=next;
                Visual.Width=_photo.Width=f.Width;
                Visual.Height=_photo.Height=f.Height;
                _photo.Data=AperturePath(f.Width,f.Height,f.Radius);
                _rim.Width=_shade.Width=f.Width+2*f.Border;
                _rim.Height=_shade.Height=f.Height+2*f.Border;
                _rim.Visibility=f.Border>0?Visibility.Visible:Visibility.Collapsed;
                _rim.Data=AperturePath(_rim.Width,_rim.Height,f.Radius+f.Border);
                Canvas.SetLeft(_shade,-f.Border);Canvas.SetTop(_shade,-f.Border);
                Canvas.SetLeft(_rim,-f.Border);Canvas.SetTop(_rim,-f.Border);
            }
            _focus.Matrix=new(1/f.USize,0,0,1/f.VSize,-f.U/f.USize,-f.V/f.VSize);
            if(_blur!=f.Blur||_offset!=f.Offset||_opacity!=f.Shadow||changed)
            {
                _blur=f.Blur;_offset=f.Offset;_opacity=f.Shadow;
                Shadow();
            }
        }
    }

    private static Grid PortraitChoices(PortraitShape? current,Action<PortraitShape?> choose,bool compact)
    {
        if(current==PortraitShape.Frameless)current=null;
        var row=Matrix([-1,-1,-1,-1,-1,-1]);
        row.ColumnSpacing=compact?2:4;
        string[] names=[Ui("无框"),Ui("方形"),Ui("横向"),Ui("纵向"),Ui("原比例"),Ui("圆形")];
        for(int i=0;i<names.Length;i++)
        {
            var shape=i==0?(PortraitShape?)null:(PortraitShape)(i-1);
            bool on=shape==current;
            var ink=on?White:Text;
            var face=Rail(3,true);
            var icon=new Grid {Width=24,Height=20,HorizontalAlignment=HorizontalAlignment.Center};
            var (w,h,r)=i switch { 0=>(19,13,1),1=>(16,16,5),2=>(20,13,4),3=>(12,17,4),4=>(21,12,2),_=>(17,17,9)};
            icon.Children.Add(new Border{Width=w,Height=h,CornerRadius=new(r),BorderThickness=new(1.45),
                BorderBrush=ColorOf(ink),HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center});
            if(i==0)icon.Children.Add(new Border{Width=23,Height=1.4,Background=ColorOf(ink),RenderTransformOrigin=new(.5,.5),
                RenderTransform=new RotateTransform{Angle=-38}});
            face.Children.Add(icon);
            if(!compact)
            {
                var label=Copy(names[i],11,ink,on?(ushort)630:(ushort)480);
                label.HorizontalAlignment=HorizontalAlignment.Center;
                face.Children.Add(label);
            }
            var button=ActionKey(face,Ui("画中画形状 · ")+names[i],()=>choose(shape),0,compact?31:50,on?AccentBlue:Well,8);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetItemStatus(button,on?Ui("已选择"):Ui("未选择"));
            Put(row,button,i);
        }
        return row;
    }
}

using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Media.Editing;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    // Drag a single paused video frame, commit once. No player rebuild per pointer event.
    private async Task EditVideoFraming(LayerClip layer)
    {
        if (!Ready || _dialog || layer.Kind!=LayerType.Video || !_tracks.TryGetValue(layer.MediaId,out var media)) return;
        PausePlayback();
        _dialog=true;
        var initial=Edit;
        try
        {
            var fit=media.Frame(layer with {Scale=100},new CaptureSize(432,250));
            int width=fit.Width,height=fit.Height;
            long at=Math.Clamp(_position-layer.Start,0,Math.Max(0,layer.Length-1))+layer.Offset;
            at=Math.Min(at,Math.Max(0,media.Duration-1));
            var input=media.VideoOnly();
            using var thumb=await input.GetThumbnailAsync(EditSession.Time(at),width*2,height*2,VideoFramePrecision.NearestFrame);
            var bitmap=new BitmapImage();
            await bitmap.SetSourceAsync(thumb);
            if (_closed || initial!=Edit) return;
            var body=Rail(12,true);
            body.Width=432;
            var viewport=new Canvas { Width=width, Height=height, Background=ColorOf(0x151618),
                Clip=new RectangleGeometry { Rect=new Windows.Foundation.Rect(0,0,width,height) } };
            var frame=new Image { Source=bitmap, Stretch=Stretch.Fill, IsHitTestVisible=false };
            viewport.Children.Add(frame);
            var outer=Tile(0x151618,9);
            outer.Height=height; outer.Width=width; outer.Child=viewport; outer.HorizontalAlignment=HorizontalAlignment.Center;
            body.Children.Add(outer);
            var values=layer.Framing??VideoFraming.Default;
            double zoom=values.Zoom/100d, fx=values.X/100d, fy=values.Y/100d;
            var row=Matrix([48,-1,56,48]);
            Put(row,Copy("取景",12,Text,650));
            var slide=Put(row,new Slider { Minimum=100,Maximum=400,StepFrequency=1,Value=values.Zoom,
                IsThumbToolTipEnabled=false },1);
            var size=Put(row,Copy("",12,Sub,520),2); size.HorizontalAlignment=HorizontalAlignment.Center;
            void Move()
            {
                zoom=slide.Value/100;
                frame.Width=width*zoom; frame.Height=height*zoom;
                Canvas.SetLeft(frame,-fx*(frame.Width-width));
                Canvas.SetTop(frame,-fy*(frame.Height-height));
                size.Text=$"{slide.Value:0}%";
            }
            void Reset() { fx=fy=.5; slide.Value=100; Move(); }
            Put(row,Word("复位","恢复原始取景",Reset,44,fill:Well),3);
            body.Children.Add(row);
            body.Children.Add(Tip("滚轮或滑杆放大，在画面内拖动取景。外框的位置和尺寸保持不变。"));
            slide.ValueChanged+=(_,_)=>Move();
            viewport.PointerWheelChanged+=(_,e)=>
            {
                var delta=e.GetCurrentPoint(viewport).Properties.MouseWheelDelta;
                slide.Value=Math.Clamp(slide.Value+delta/12d,100,400);
                e.Handled=true;
            };
            uint? pointer=null;
            double anchorX=0,anchorY=0,startX=0,startY=0;
            viewport.PointerPressed+=(_,e)=>
            {
                var pt=e.GetCurrentPoint(viewport);
                if(pointer!=null || !pt.Properties.IsLeftButtonPressed || !viewport.CapturePointer(e.Pointer))return;
                pointer=e.Pointer.PointerId; anchorX=pt.Position.X;anchorY=pt.Position.Y;startX=fx;startY=fy;
                e.Handled=true;
            };
            viewport.PointerMoved+=(_,e)=>
            {
                if(pointer!=e.Pointer.PointerId)return;
                var pt=e.GetCurrentPoint(viewport);
                if(!pt.Properties.IsLeftButtonPressed){viewport.ReleasePointerCapture(e.Pointer);pointer=null;return;}
                if(zoom>1)
                {
                    fx=Math.Clamp(startX-(pt.Position.X-anchorX)/(width*(zoom-1)),0,1);
                    fy=Math.Clamp(startY-(pt.Position.Y-anchorY)/(height*(zoom-1)),0,1);
                    Move();
                }
                e.Handled=true;
            };
            viewport.PointerReleased+=(_,e)=>{if(pointer==e.Pointer.PointerId){pointer=null;viewport.ReleasePointerCapture(e.Pointer);}};
            viewport.PointerCaptureLost+=(_,_)=>pointer=null;
            viewport.DoubleTapped+=(_,_)=>Reset();
            Move();
            var dialog=new ContentDialog { Title="画中画取景",XamlRoot=_root.XamlRoot,Content=body,
                PrimaryButtonText="应用",CloseButtonText="取消",DefaultButton=ContentDialogButton.Primary };
            if(await dialog.ShowAsync()!=ContentDialogResult.Primary || !Ready || Edit!=initial) return;
            VideoFraming? result=zoom<=1 ? null : new((int)Math.Round(zoom*100),(int)Math.Round(fx*100),(int)Math.Round(fy*100));
            if (_session!.SetLayer(layer with { Framing=result })) Changed(_position);
        }
        catch(Exception ex){ Notify("无法调整取景。"+ex.Message); }
        finally { _dialog=false; }
    }
}

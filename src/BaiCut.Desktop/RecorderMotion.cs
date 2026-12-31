using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;

namespace BaiCut.Desktop;

/// DogSC v0.4.4 RecorderMotion. Animate presentation properties independently
/// of the capture callback. Only the short HWND resize needs the UI frame clock.
internal static class RecorderMotion
{
    private static readonly Windows.UI.ViewManagement.UISettings Settings=new();
    internal static bool Allowed=>Settings.AnimationsEnabled &&
        (Program.Inspect==null || Program.FixturePid!=0 || Program.SurfaceCheck);

    public static void Spring(FrameworkElement element,float? from,float to=1,bool morph=false,bool? below=null)
    {
        if(!Allowed)return;
        var visual=ElementCompositionPreview.GetElementVisual(element);
        double w=element.ActualWidth>0?element.ActualWidth:element.Width;
        double h=element.ActualHeight>0?element.ActualHeight:element.Height;
        if(!double.IsFinite(w) || !double.IsFinite(h))return;
        visual.CenterPoint=new Vector3((float)w/2,(float)(below==true?0:below==false?h:h/2),0);
        var spring=visual.Compositor.CreateSpringVector3Animation();
        spring.Period=TimeSpan.FromMilliseconds(morph?423:315);
        spring.DampingRatio=morph ? .90f : .875f;
        if(from.HasValue)spring.InitialValue=new Vector3(from.Value,from.Value,1);
        spring.FinalValue=new Vector3(to,to,1);
        visual.StartAnimation("Scale",spring);
    }

    public static void Cue(FrameworkElement element)
    {
        if(!Allowed)return;
        var visual=ElementCompositionPreview.GetElementVisual(element);
        var fade=visual.Compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0,0f);
        fade.InsertKeyFrame(1,(float)element.Opacity,visual.Compositor.CreateCubicBezierEasingFunction(
            new Vector2(.12f,.58f),new Vector2(.35f,1)));
        fade.Duration=TimeSpan.FromMilliseconds(150);
        visual.StartAnimation("Opacity",fade);
    }
}

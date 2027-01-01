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

    // DogSC EditorDesignTokens.SpringMotion.snappy. Move the pill only.
    // Labels, accessibility targets and pointer hit boxes remain stationary.
    public static void Slide(FrameworkElement element, double offset)
    {
        if (!Allowed || offset == 0) return;
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var spring = visual.Compositor.CreateSpringVector3Animation();
        spring.Period = TimeSpan.FromMilliseconds(245);
        spring.DampingRatio = .815f;
        spring.InitialValue = new Vector3((float)offset, 0, 0);
        spring.FinalValue = Vector3.Zero;
        visual.StartAnimation("Translation", spring);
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

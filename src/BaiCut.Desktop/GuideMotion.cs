using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace BaiCut.Desktop;

// Transform and opacity tracks run on the compositor. No render loop, media player or timer.
internal sealed class GuideMotion(double seconds)
{
    private readonly Storyboard _story = new();

    internal void Track(UIElement target, string property, params (double At, double Value)[] points)
    {
        DependencyObject node = target;
        if (property != "Opacity")
        {
            if (target.RenderTransform is not CompositeTransform t)
            {
                t = new CompositeTransform();
                target.RenderTransform = t;
            }
            node = t;
        }
        var path = new DoubleAnimationUsingKeyFrames();
        foreach (var (at, value) in points)
            path.KeyFrames.Add(new EasingDoubleKeyFrame
            {
                KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromSeconds(seconds * at)), Value = value,
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
            });
        Storyboard.SetTarget(path, node);
        Storyboard.SetTargetProperty(path, property);
        _story.Children.Add(path);
    }

    internal void Start(bool motion)
    {
        _story.Begin();
        if (!motion) _story.SkipToFill();
    }

    internal void OnFinish(Action done) => _story.Completed += (_, _) => done();
    internal void Stop() => _story.Stop();
}

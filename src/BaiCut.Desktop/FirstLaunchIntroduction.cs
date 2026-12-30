using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;

namespace BaiCut.Desktop;

internal sealed partial class RecorderWindow
{
    private bool _introducing;

    private void FinishIntroduction()
    {
        if (!_introducing || _closing || _sheet != Sheet.Guide) return;
        _introducing = false;
        Render();
    }

    // Keep DogSC's 3.58 s soft-light timing inside the card. The bar stays usable throughout.
    private Canvas IntroductionCard()
    {
        var card = Row(302, 164);
        var stage = Row(302, 164);
        var motion = new GuideMotion(3.58);
        var bloom = Box(272, 134, 68, Wash);
        var gradient = new RadialGradientBrush();
        gradient.GradientStops.Add(new GradientStop { Offset = 0, Color = Ink(0x62BCFF, 100).Color });
        gradient.GradientStops.Add(new GradientStop { Offset = 1, Color = Ink(0x86A6FD, 0).Color });
        bloom.Background = gradient;
        bloom.RenderTransformOrigin = new Point(.5, .5);
        Place(stage, bloom, 15, 0);
        var icon = Place(stage, new Image
        {
            Width = 64, Height = 64,
            Source = new BitmapImage(new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", "BaiCut.png"))),
            RenderTransformOrigin = new Point(.5, .5)
        }, 119, 17);
        var title = Place(stage, TextSlot("欢迎使用 BaiCut", 270, 30, 17, TextInk, 660, HorizontalAlignment.Center), 16, 85);
        Place(stage, TextSlot("点按或按 Esc 跳过开场", 270, 24, 11.5, Muted, 500, HorizontalAlignment.Center), 16, 123);
        Place(card, Key(stage, 302, 164, "跳过开场", FinishIntroduction, Surface, Surface, 14, false), 0, 0);
        foreach (var axis in new[] { "ScaleX", "ScaleY" })
        {
            motion.Track(bloom, axis, (0, .12), (1.6 / 3.58, 1.03), (3.3 / 3.58, 1.08));
            motion.Track(icon, axis, (0, .1), (.37, 1.08), (.5, 1), (.67, 1), (.95, .43));
        }
        motion.Track(bloom, "Opacity", (0, 0), (.07, 1), (.7, 1), (.95, 0));
        motion.Track(icon, "TranslateY", (0, 41), (.46, 0), (.67, 0), (.95, -21));
        motion.Track(icon, "TranslateX", (0, 0), (.67, 0), (.95, -121));
        motion.Track(title, "Opacity", (0, 0), (.18, 0), (.41, 1), (.72, 1), (1, 0));
        if (_motion)
        {
            motion.OnFinish(() => { if (card == _card) FinishIntroduction(); });
            card.Loaded += (_, _) => { if (card == _card) motion.Start(true); };
            card.Unloaded += (_, _) => motion.Stop();
        }
        return card;
    }
}

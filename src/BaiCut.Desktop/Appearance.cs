using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;
using Windows.UI.Text;
using ShapePath = Microsoft.UI.Xaml.Shapes.Path;

namespace BaiCut.Desktop;

internal sealed partial class TransparentBackdrop : SystemBackdrop
{
    private readonly Windows.UI.Composition.Compositor _compositor = new();

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop target, XamlRoot root)
    {
        base.OnTargetConnected(target, root);
        target.SystemBackdrop = _compositor.CreateColorBrush(Colors.Transparent);
    }

    protected override void OnDefaultSystemBackdropConfigurationChanged(ICompositionSupportsSystemBackdrop target, XamlRoot root)
    {
        // This transparent brush is independent of the system acrylic / mica theme.
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop target)
    {
        target.SystemBackdrop = null;
        base.OnTargetDisconnected(target);
    }
}

internal sealed partial class RecorderWindow
{
    private bool Dark => _settings.Dark;
    private static SolidColorBrush Ink(uint rgb, byte alpha = 255) => new(
        Color.FromArgb(alpha, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
    private SolidColorBrush Surface => Ink(Dark ? 0x141414u : 0xFFFFFFu);
    private SolidColorBrush TextInk => Ink(Dark ? 0xF4F6F9u : 0x181C24u);
    private SolidColorBrush Secondary => Ink(Dark ? 0xAAB2BDu : 0x5B626Du);
    private SolidColorBrush Muted => Ink(Dark ? 0x939DAAu : 0x68717Du);
    private SolidColorBrush Accent => Ink(Dark ? 0x88C3FFu : 0x285CC1u);
    private SolidColorBrush Inverse => Ink(Dark ? 0x09182Fu : 0xFFFFFFu);
    private SolidColorBrush Wash => Ink(Dark ? 0x88C3FFu : 0x155FC5u, Dark ? (byte)41 : (byte)25);
    private SolidColorBrush Well => Ink(Dark ? 0x29292Cu : 0xEBEBEDu);
    private SolidColorBrush Soft => Ink(Dark ? 0x27272Au : 0xF5F5F6u);
    private SolidColorBrush Hairline => Ink(Dark ? 0xFFFFFFu : 0x172036u, Dark ? (byte)42 : (byte)26);
    private SolidColorBrush Danger => Ink(Dark ? 0xFF9388u : 0xB6352Cu);
    private static SolidColorBrush Empty => new(Colors.Transparent);

    private static T Place<T>(Canvas canvas, T element, double x, double y) where T : FrameworkElement
    {
        Canvas.SetLeft(element, x);
        Canvas.SetTop(element, y);
        canvas.Children.Add(element);
        return element;
    }

    private static Border Box(double width, double height, double radius, Brush fill) => new()
    {
        Width = width,
        Height = height,
        Background = fill,
        CornerRadius = new CornerRadius(radius)
    };

    private TextBlock Label(string text, double size = 13, Brush? color = null, int weight = 500,
        double width = double.NaN, double height = double.NaN) => new()
        {
            Text = text,
            FontSize = size,
            FontWeight = new FontWeight { Weight = (ushort)weight },
            FontFamily = new FontFamily("Segoe UI Variable Text, Microsoft YaHei UI"),
            Foreground = color ?? TextInk,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap,
            Width = width,
            Height = height,
            IsTextScaleFactorEnabled = false,
            TextLineBounds = TextLineBounds.Tight,
            IsHitTestVisible = false
        };

    private static Grid Center(FrameworkElement child, double width, double height)
    {
        var slot = new Grid { Width = width, Height = height };
        child.HorizontalAlignment = HorizontalAlignment.Center;
        child.VerticalAlignment = VerticalAlignment.Center;
        slot.Children.Add(child);
        return slot;
    }

    private Button Key(FrameworkElement child, double width, double height, string title, Action action,
        Brush? normal = null, Brush? hover = null, double radius = 10, bool hint = true)
    {
        var rest = normal ?? Empty;
        var hot = hover ?? Wash;
        var b = new Button
        {
            Style = (Style)Application.Current.Resources["BarButton"],
            Content = child,
            Width = width,
            Height = height,
            Background = rest,
            CornerRadius = new CornerRadius(radius)
        };
        AutomationProperties.SetName(b, title);
        if (hint) ToolTipService.SetToolTip(b, title);
        b.PointerEntered += (_, _) => b.Background = hot;
        b.PointerExited += (_, _) => b.Background = rest;
        b.Click += (_, _) => action();
        // Keep text and glyphs on their original pixel grid. The button's
        // background transition supplies feedback without a scale spring.
        return b;
    }


    private static void Pulse(FrameworkElement ring)
    {
        var story = new Storyboard();
        var glow = new DoubleAnimation
        {
            From = .06,
            To = .32,
            Duration = new Duration(TimeSpan.FromMilliseconds(960)),
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever
        };
        Storyboard.SetTarget(glow, ring);
        Storyboard.SetTargetProperty(glow, "Opacity");
        story.Children.Add(glow);
        ring.Loaded += (_, _) => story.Begin();
        ring.Unloaded += (_, _) => story.Stop();
    }

    private static void FadeIn(UIElement element, int milliseconds, double travel = 0)
    {
        var story = new Storyboard();
        var fade = new DoubleAnimation
        {
            From = 0.12,
            To = 1,
            Duration = new Duration(TimeSpan.FromMilliseconds(milliseconds)),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(fade, element);
        Storyboard.SetTargetProperty(fade, "Opacity");
        story.Children.Add(fade);
        if (travel != 0)
        {
            var motion = new TranslateTransform();
            element.RenderTransform = motion;
            var move = new DoubleAnimation
            {
                From = travel,
                To = 0,
                Duration = fade.Duration,
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            Storyboard.SetTarget(move, motion);
            Storyboard.SetTargetProperty(move, "Y");
            story.Children.Add(move);
        }
        story.Begin();
    }

    // All marks use a 20-unit drawing grid. The tint and outline are separate for disabled states.
    private Canvas Icon(string name, Brush? stroke = null, double size = 20, bool muted = false)
    {
        var color = stroke ?? TextInk;
        var glyph = new Canvas { Width = size, Height = size, IsHitTestVisible = false };
        var c = Place(glyph, new Canvas
        {
            Width = 20,
            Height = 20,
            RenderTransform = new ScaleTransform { ScaleX = size / 20, ScaleY = size / 20 }
        }, 0, 0);
        void Dot(double x, double y, double r) => Place(c, new Ellipse
        { Width = r * 2, Height = r * 2, Fill = color }, x - r, y - r);
        void Rect(double x, double y, double w, double h, double r, bool fill = false, bool tint = false)
        {
            if (tint) Place(c, new Rectangle { Width = w, Height = h, RadiusX = r, RadiusY = r, Fill = color, Opacity = .16 }, x, y);
            Place(c, new Rectangle
            {
                Width = w,
                Height = h,
                RadiusX = r,
                RadiusY = r,
                Fill = fill ? color : null,
                Stroke = fill ? null : color,
                StrokeThickness = fill ? 0 : 1.55
            }, x, y);
        }
        void Line(string geometry, bool filled = false, double opacity = 1)
        {
            var shape = (ShapePath)Microsoft.UI.Xaml.Markup.XamlReader.Load(
                $"<Path xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' Data='{geometry}'/>");
            if (filled) shape.Fill = color;
            else
            {
                shape.Stroke = color;
                shape.StrokeThickness = Math.Max(1.45, 25 / size);
                shape.StrokeLineJoin = PenLineJoin.Round;
                shape.StrokeStartLineCap = shape.StrokeEndLineCap = PenLineCap.Round;
            }
            shape.Opacity = opacity;
            c.Children.Add(shape);
        }
        switch (name)
        {
            case "window":
                Rect(2.2, 3.2, 15.6, 13.6, 2.6);
                Line("M3 7.5H17");
                Dot(5.5, 5.6, .78); Dot(7.9, 5.6, .78);
                break;
            case "region":
                Line("M2 7V3H6 M14 3H18V7 M18 13V17H14 M6 17H2V13 M6.5 10H13.5 M10 6.5V13.5");
                break;
            case "cast":
                Line("M3 8V5Q3 3 5 3H15Q17 3 17 5V14Q17 16 15 16H12 M3 10C6.8 10 9.8 13 9.8 16.8 M3 13.3C5 13.3 6.4 14.9 6.4 16.8");
                Dot(3,16.7,2.2); break;
            case "phone":
                Rect(4.6,1.3,10.8,17.4,2.8);
                Line("M8.7 3.5L11.3 3.5 M8.5 16.5L11.5 16.5");
                break;
            case "monitor":
                Rect(1.7, 3.5, 16.6, 11.7, 2.8, tint: true);
                Line("M10 14.5V17 M7 17H13");
                break;
            case "selector": Line("M7.3 5.8L10 3.2 12.7 5.8 M7.3 14.2L10 16.8 12.7 14.2"); break;
            case "mic":
                Rect(7, 2.3, 6, 10.5, 3, tint: true);
                Line("M4.5 9.7C4.5 16.9 15.5 16.9 15.5 9.7 M10 15.3V17.5");
                break;
            case "camera":
                Rect(1.9, 5.4, 11.3, 9.3, 2.3, tint: true);
                Line("M13.4 8.5L17.9 5.9V14.1L13.4 11.5");
                break;
            case "cursor":
                const string pointer = "M3.4 2.8L16 9.1L10.9 10.6L14.5 15.8L12.1 17.5L8.5 12.2L5.6 16.5Z";
                Line(pointer, true, .16); Line(pointer);
                break;
            case "speaker":
                const string speaker = "M3.2 7.9H6.3L10.4 4.9V15.1L6.3 12.1H3.2Z";
                Line(speaker, true, .17); Line(speaker);
                if (muted) Line("M13.3 8.3L17 12 M13.3 12L17 8.3");
                else Line("M13.6 7.4C17.6 7.4 17.6 12.6 13.6 12.6");
                break;
            case "more": Dot(5, 10, 1.6); Dot(10, 10, 1.6); Dot(15, 10, 1.6); break;
            case "pause": Rect(5.6, 4.6, 3.1, 10.8, 1.25, true); Rect(11.3, 4.6, 3.1, 10.8, 1.25, true); break;
            case "play": Line("M6 3.8L16 10 6 16.2Z", true); break;
            case "check": Line("M3.1 10.3L7.8 14.5 16.8 5.6"); break;
            case "close": Line("M5.4 5.4L14.6 14.6 M14.6 5.4L5.4 14.6"); break;
            case "folder":
                const string f = "M2.2 6Q2.2 4.2 4 4.2H8L10 6.5H16Q17.8 6.5 17.8 8.3V14Q17.8 15.8 16 15.8H4Q2.2 15.8 2.2 14Z";
                Line(f, true, .13); Line(f); break;
            case "memo-up": Line("M4.5 12.5L10 7 15.5 12.5"); break;
            case "memo-down": Line("M4.5 7.5L10 13 15.5 7.5"); break;
            case "memo-edit": Line("M3 17L4 12.8 13.7 3.1Q14.8 2 16 3L17 4Q18 5.2 16.9 6.3L7.2 16Z M12.1 4.8L15.2 7.9"); break;
            case "memo-settings":
                Line("M3 6H6 M10 6H17 M3 14H10 M14 14H17");
                Dot(8,6,2.4); Dot(12,14,2.4); break;
            case "script":
                Rect(2.5,2,15,16,3);
                Line("M5.8 6.1H14.2 M5.8 9.7H14.2 M5.8 13.3H10.5");
                break;
            case "mirror":Line("M10 1.7V18.3 M7 4L2 15H7Z M13 4L18 15H13Z");break;
            case "sparkle":Line("M8.2 3.2Q9.1 9 14.9 10.1Q9.2 11 8.2 17Q7.2 11.1 1.6 10.1Q7.2 9 8.2 3.2Z M15.1 1.9V6.8 M12.7 4.4H17.6 M16 14V17.8 M14.1 16H17.9");break;
            case "redo": Line("M2.9 3.8V8.6H7.7 M3 8.2A7 7 0 1 1 3.9 13.4"); break;
            case "bin":
                Line("M2.8 5.2H17.2 M7.3 4.7V3.1Q7.3 2.2 8.2 2.2H11.8Q12.7 2.2 12.7 3.1V4.7 M4.7 5.3L5.5 16Q5.6 17.6 7.2 17.6H12.8Q14.4 17.6 14.5 16L15.3 5.3 M8.3 8.5V14 M11.7 8.5V14");break;
            case "info": Rect(2.1,2.1,15.8,15.8,7.9);Dot(10,6.5,.95);Line("M9.1 9.5H10V13.6H11");break;
            case "alert": Line("M9 3Q10 1.4 11 3L18 15.4Q18.8 17 17 17H3Q1.2 17 2 15.4Z M10 7.2V11");Dot(10,14,.88);break;
            case "keyboard":
                Rect(1.4,4.2,17.2,11.6,2.4);
                for(int i=0;i<4;i++){Dot(4.6+i*3.6,7.5,.75);Dot(4.6+i*3.6,10.4,.75);}
                Line("M7 13.2H13");break;
            case "flag": Line("M4.5 17V3.5C8.5 1 10 6.5 16 3.4V11C10 14.3 8.5 8.6 4.5 11.2"); break;
            case "arrow": Line("M7.8 4.9L13 10 7.8 15.1"); break;
            case "sun":
                Rect(6.2, 6.2, 7.6, 7.6, 3.8);
                Line("M10 1V3.2 M10 16.8V19 M1 10H3.2 M16.8 10H19 M3.6 3.6L5.2 5.2 M14.8 14.8L16.4 16.4 M3.6 16.4L5.2 14.8 M14.8 5.2L16.4 3.6"); break;
            case "moon": Line("M15 15.6A8 8 0 0 1 7.8 2.5A7.9 7.9 0 0 0 17 12.3Q16.7 14.2 15 15.6Z"); break;
            case "power": Line("M10 2.2V9.6 M5.5 4.5A7.2 7.2 0 1 0 14.5 4.5"); break;
            case "video": Rect(2, 4, 16, 12, 3); Line("M8.1 6.8L13.1 10 8.1 13.2Z", true); break;
            case "grip": Rect(6, 3.4, 1.9, 13.2, .95, true); Rect(10.6, 5.2, 1.85, 9.6, .9, true); break;
            case "warning": Line("M10 3L18 17H2Z M10 8V11"); Dot(10, 14, .85); break;
        }
        if (muted && name is "mic" or "cursor" or "camera") Line("M3.5 3.5L16.5 16.5");
        return glyph;
    }
}

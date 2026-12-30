using System.Globalization;
using System.Xml.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;
using Windows.Storage.Streams;

namespace BaiCut.Desktop;

// The standalone SVG and the Windows compositor share the same paths, spline
// control points and timing. Only the flight to a live control is platform-specific.
internal sealed class BrandScene
{
    private static readonly XNamespace Svg = "http://www.w3.org/2000/svg";
    private const double Y = -50, Side = 400;
    private readonly Canvas _back, _mark, _name;
    private readonly Storyboard _clock = new();
    private readonly double _unit, _density;
    public Canvas View { get; }

    public BrandScene(double width, double height, double dpi, bool dark)
    {
        _unit = Math.Min(width, height) / 1080;
        _density = dpi;
        View = new Canvas { Width = width, Height = height };
        Canvas Plane()
        {
            var canvas = new Canvas { Width = width, Height = height };
            View.Children.Add(canvas);
            return canvas;
        }
        _back = Plane();
        _back.Background = new SolidColorBrush(dark ? Microsoft.UI.Colors.Black : Microsoft.UI.Colors.White);
        _mark = Plane();
        _name = Plane();
        _mark.RenderTransformOrigin = new Point(.5, .5 + _unit * Y / height);
    }

    public async Task Prepare(bool dark)
    {
        using var stream = typeof(BrandScene).Assembly.GetManifestResourceStream("BaiCut.Intro.svg")
            ?? throw new InvalidDataException("Missing brand artwork.");
        var root = XElement.Load(stream).Element(Svg + "g")!;
        var duration = Number(root, "data-duration");
        var images = new Dictionary<string, SvgImageSource>();
        foreach (var layer in root.Elements(Svg + "g"))
        {
            var art = new XElement(layer.Descendants(Svg + "svg").Single());
            double w = Number(art, "width") * _unit, h = Number(art, "height") * _unit;
            art.SetAttributeValue("x", null);
            art.SetAttributeValue("y", null);
            var xml = art.ToString(SaveOptions.DisableFormatting);
            if (dark) xml = xml.Replace("#000", "#fff");
            if (!images.TryGetValue(xml, out var source))
            {
                source = new SvgImageSource { RasterizePixelWidth = Math.Ceiling(w * _density * 1.1) };
                using var data = new InMemoryRandomAccessStream();
                using (var writer = new DataWriter(data))
                {
                    writer.WriteString(xml);
                    await writer.StoreAsync();
                    writer.DetachStream();
                }
                data.Seek(0);
                if (await source.SetSourceAsync(data) != SvgImageSourceLoadStatus.Success)
                    throw new InvalidDataException("Cannot prepare vector layer.");
                images[xml] = source;
            }
            var host = (string?)layer.Attribute("data-layer") switch { "mark" => _mark, "name" => _name, _ => _back };
            var image = new Image { Source = source, Width = w, Height = h, Stretch = Stretch.Fill,
                IsHitTestVisible = false, RenderTransformOrigin = new Point(.5, .5), RenderTransform = new CompositeTransform() };
            Canvas.SetLeft(image, (View.Width - w) / 2);
            Canvas.SetTop(image, (View.Height - h) / 2);
            host.Children.Add(image);
            foreach (var a in layer.Descendants().Where(v => v.Attribute("data-key") != null))
            {
                var key = (string)a.Attribute("data-key")!;
                var values = ((string)a.Attribute("values")!).Split(';');
                var times = ((string)a.Attribute("keyTimes")!).Split(';');
                var splines = ((string)a.Attribute("keySplines")!).Split(';');
                var frames = new Frame[values.Length];
                for (int i = 0; i < frames.Length; ++i)
                {
                    var value = Parse(values[i].Split(' ')[key == "y" ? 1 : 0]);
                    var s = i == 0 ? [0d, 0, 1, 1] : splines[i-1].Split(' ').Select(Parse).ToArray();
                    frames[i] = new(Parse(times[i]) * duration, key is "x" or "y" ? value * _unit : value, s[0], s[1], s[2], s[3]);
                }
                Track(image, key, frames);
            }
        }
    }

    private static double Parse(string v) => double.Parse(v, CultureInfo.InvariantCulture);
    private static double Number(XElement e, string key) => Parse((string)e.Attribute(key)!);
    private readonly record struct Frame(double Time, double Value, double X1 = .34, double Y1 = 0, double X2 = .30, double Y2 = 1);

    private void Track(UIElement visual, string key, params Frame[] frames)
    {
        if (key == "scale") { Track(visual, "ScaleX", frames); Track(visual, "ScaleY", frames); return; }
        DependencyObject target = visual;
        if (key != "opacity")
        {
            if (visual.RenderTransform is not CompositeTransform) visual.RenderTransform = new CompositeTransform();
            target = visual.RenderTransform;
        }
        var path = new DoubleAnimationUsingKeyFrames();
        foreach (var p in frames)
            path.KeyFrames.Add(new SplineDoubleKeyFrame {
                KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromSeconds(p.Time)), Value = p.Value,
                KeySpline = new KeySpline { ControlPoint1 = new(p.X1, p.Y1), ControlPoint2 = new(p.X2, p.Y2) }
            });
        Storyboard.SetTarget(path, target);
        Storyboard.SetTargetProperty(path, key switch {
            "opacity" => "Opacity", "x" => "TranslateX", "y" => "TranslateY", "angle" => "Rotation", _ => key });
        _clock.Children.Add(path);
    }

    public void Land(Point point, double size)
    {
        double dx = point.X - View.Width / 2, dy = point.Y - (View.Height / 2 + Y * _unit);
        _mark.RenderTransform = new CompositeTransform();
        Track(_back, "opacity", new(0, 0), new(.24, 1, .18,.78,.19,1), new(3.12, 1), new(4.09, 0, .34,0,.40,1));
        Track(_name, "opacity", new(0, 1), new(3.05, 1), new(3.59, 0));
        Track(_name, "y", new(0, 0), new(3.05, 0), new(3.59, -12 * _unit));
        Track(_mark, "x", new(0,0), new(3.08,0), new(4.12, dx, .40,0,.38,1));
        Track(_mark, "y", new(0,0), new(3.08,0), new(4.12, dy, .36,0,.41,1));
        Track(_mark, "scale", new(0,1), new(3.08,1), new(4.12, size / (Side * _unit), .40,0,.38,1));
        Track(_mark, "opacity", new(0,1), new(3.92,1), new(4.18,0));
    }

    public void Begin(Action done)
    {
        _clock.Completed += (_, _) => done();
        _clock.Begin();
    }
    public void Still(double seconds)
    {
        _clock.Pause();
        _clock.SeekAlignedToLastTick(TimeSpan.FromSeconds(seconds));
    }
    public void Stop()
    {
        _clock.Stop();
        _clock.Children.Clear();
        _back.Children.Clear();
        _mark.Children.Clear();
        _name.Children.Clear();
        View.Children.Clear();
    }
}

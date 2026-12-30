using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private GuideMotion? _lesson;

    private void StopLesson()
    {
        _lesson?.Stop();
        _lesson = null;
    }

    // DogSC EditorLesson uses a 284 x 68 stage and a 3.3 second normalised clock.
    // The miniature clips are generated locally, independent of the actual timeline.
    private void PlayLesson(Canvas scene, string target)
    {
        StopLesson();
        scene.Children.Clear();
        scene.Clip = new RectangleGeometry { Rect = new Rect(0, 0, 284, 68) };
        var motion = _lesson = new GuideMotion(3.3);
        uint accent = _dark ? 0x83B7FFu : Blue, line = _dark ? 0x525869u : 0xCCD2DDu;

        Border RectAt(double x, double y, double width, double height, uint color, double radius = 4)
        {
            var box = Pin(scene, Tile(color, radius), x, y);
            box.Width = width; box.Height = height;
            return box;
        }

        Border Picture(int index, double x, double y, double w, double h = 34, bool selected = false)
        {
            (uint light, uint deep) = index switch
            {
                2 => (0x78B6EFu, 0x28498Cu), 3 => (0xF8BB82u, 0xA8485Bu),
                4 => (0xB3A5FFu, 0x64429Cu), _ => (0x76DACCu, 0x167179u)
            };
            var box = RectAt(x, y, w, h, deep, 5);
            var sky = new LinearGradientBrush { StartPoint = new Point(.25, 0), EndPoint = new Point(.8, 1) };
            sky.GradientStops.Add(new GradientStop { Color = Paint(light), Offset = 0 });
            sky.GradientStops.Add(new GradientStop { Color = Paint(deep), Offset = 1 });
            box.Background = sky;
            var frame = new Grid();
            box.Child = frame;
            frame.Children.Add(new Border { Background = ColorOf(White, 184), CornerRadius = new CornerRadius(7),
                Width = 8, Height = 8, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 6, 9, 0) });
            frame.Children.Add(new Border { Background = ColorOf(deep, 166), Height = h * .33, VerticalAlignment = VerticalAlignment.Bottom,
                CornerRadius = new CornerRadius(14, 30, 4, 4) });
            if (selected) { box.BorderBrush = ColorOf(accent); box.BorderThickness = new Thickness(2); }
            return box;
        }

        void Slide(UIElement item, double distance, double start = .2, double end = .71) =>
            motion.Track(item, "TranslateX", (0, 0), (start, 0), (end, distance));
        void Lift(UIElement item, double height = 8) =>
            motion.Track(item, "TranslateY", (0, 0), (.08, 0), (.2, -height), (.72, -height), (.86, 0));
        void Cursor(double x, double y, double distance, double lift = 8)
        {
            var pointer = Pin(scene, new Microsoft.UI.Xaml.Shapes.Polygon
            {
                Points = new PointCollection { new(1, 1), new(14, 7), new(9, 9), new(13, 14), new(10, 16), new(6, 10), new(2, 14) },
                Stroke = ColorOf(White), StrokeThickness = 1.1, Fill = ColorOf(0x1A2236)
            }, x, y);
            Slide(pointer, distance);
            Lift(pointer, lift);
        }
        void Cap(string command, double x, double y, double at = 0)
        {
            var key = RectAt(x, y, 24, 24, _dark ? 0x444A56u : White, 6);
            var text = Copy(KeyLabel(KeyFor(command)), 11, Text, 640);
            text.HorizontalAlignment = HorizontalAlignment.Center;
            key.Child = text;
            if (at > 0)
            {
                var flash = RectAt(x, y, 24, 24, accent, 6);
                motion.Track(flash, "Opacity", (0, 0), (at, 0), (at + .08, .45), (at + .23, 0));
            }
        }
        switch (target)
        {
            case "editor.library":
                Picture(5, 12, 15, 60, 38);
                RectAt(86, 9, 1, 50, line);
                Slide(Picture(2, 121, 17, 68), 70, .51, .85);
                motion.Track(RectAt(117, 14, 2.5, 41, accent), "Opacity", (0, 0), (.51, 0), (.73, 1), (1, 0));
                var lifted = Picture(5, 12, 15, 62, 38, true);
                Slide(lifted, 109); Lift(lifted); Cursor(46, 35, 109);
                break;
            case "editor.canvasbar":
                Picture(2, 57, 6, 170, 56);
                var lens = RectAt(160, 26, 28, 28, White, 14);
                lens.BorderBrush = ColorOf(accent); lens.BorderThickness = new Thickness(1.8);
                lens.Child = Symbol("\uE77B", 15, 0x2F4061);
                Slide(lens, -88); Lift(lens, 11); Cursor(179, 41, -88, 11);
                break;
            case "editor.inspector":
            case "editor.export.preferences":
                RectAt(24, 8, 100, 52, line);
                var art = Picture(3, 24, 8, 100, 52);
                art.RenderTransformOrigin = new Point(.5, .5);
                foreach (string axis in new[] { "ScaleX", "ScaleY" })
                    motion.Track(art, axis, (0, 1), (.2, 1), (.71, .76));
                RectAt(142, 11, 1, 46, line);
                foreach (int y in new[] { 22, 43 })
                {
                    RectAt(162, y, 96, 3, line);
                    var fill = RectAt(162, y, y == 22 ? 19 : 36, 3, accent);
                    var knob = RectAt(y == 22 ? 176 : 193, y - 4, 11, 11, White, 6);
                    if (y == 22)
                    {
                        Slide(knob, 48);
                        motion.Track(fill, "ScaleX", (0, 1), (.2, 1), (.71, 67d / 19));
                    }
                }
                Cursor(181, 22, 48, 0);
                break;
            case "editor.timeline":
                Picture(5, 24, 17, 71);
                Slide(Picture(3, 184, 17, 74), -80, .37, .66);
                var moving = Picture(2, 104, 17, 74, selected: true);
                Slide(moving, 80); Lift(moving, 7); Cursor(130, 34, 80, 7);
                break;
            case "editor.cuts":
                Picture(5, 16, 17, 77);
                var remove = Picture(3, 93, 17, 42, selected: true);
                Slide(remove, 5, .16, .27);
                motion.Track(remove, "TranslateY", (0, 0), (.6, 0), (.84, 65));
                Slide(Picture(2, 140, 17, 47), -42, .6, .84);
                Slide(RectAt(127, 10, 2, 48, accent), -34, .32, .55);
                Cap("split", 207, 7, .11); Cap("delete", 237, 7, .53);
                Cap("cutLeft", 207, 37); Cap("cutRight", 237, 37);
                break;
            case "editor.assistant":
                for (int n = 0; n < 3; n++)
                {
                    double x = 27 + n * 81;
                    var cue = RectAt(x, 12, 63, 7, n == 0 ? accent : line);
                    var clip = Picture(5 - n, x, 24, 75, 31);
                    foreach (var box in new[] { cue, clip })
                        if (n == 0) motion.Track(box, "ScaleX", (0, 1), (.3, 1), (.63, .75));
                        else Slide(box, -19, .3, .63);
                }
                var spark = Pin(scene, Mark("sparkle", 16, White), 101, 30);
                motion.Track(spark, "TranslateX", (0, 0), (.3, 0), (.63, -19), (.9, 82));
                Lift(spark);
                break;
            default:
                var check = RectAt(32, 16, 36, 36, Tint, 18);
                check.BorderBrush = ColorOf(accent); check.BorderThickness = new Thickness(3);
                check.Child = Symbol("\uE73E", 16, accent);
                motion.Track(check, "Opacity", (0, .28), (.56, .28), (.74, 1));
                for (int n = 0; n < 7; n++)
                {
                    double x = 89 + 24 * n, delay = .11 + .09 * n;
                    RectAt(x, 29, 20, 10, line);
                    motion.Track(RectAt(x, 29, 20, 10, accent), "Opacity", (0, 0), (delay, 0), (delay + .08, 1));
                }
                break;
        }
        motion.Start(new Windows.UI.ViewManagement.UISettings().AnimationsEnabled);
    }
}

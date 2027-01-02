using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using InkPath = Microsoft.UI.Xaml.Shapes.Path;

namespace BaiCut.Desktop;

// Native WinUI port of DogSC AppLineIcon and EditorShelfSymbol, f57b469.
// The original coordinates are in a 20/22 point grid. MIT, see third_party/dogsc.
internal sealed partial class EditorWindow
{
    private const uint Chrome = InterfaceStyle.Sheet, Desk = 0xF2F2F2, Well = InterfaceStyle.Well, Blue = InterfaceStyle.Action;
    private static readonly Dictionary<string, string> LineIcons = new()
    {
        // Corresponding DogSC AppLineIcon shapes; share input symbols with the bar.
        ["\uE720"] = InterfaceStyle.Microphone,
        ["\uE765"] = InterfaceStyle.Keyboard,
        ["\uE714"] = InterfaceStyle.Camera,
        ["\uE767"] = InterfaceStyle.Volume,
        ["\uE74F"] = InterfaceStyle.Silent,
        ["focus"] = "M3.5 7 V4.5 L4.5 3.5 H7 M13 3.5 H15.5 L16.5 4.5 V7 M16.5 13 V15.5 L15.5 16.5 H13 M7 16.5 H4.5 L3.5 15.5 V13 M7.5 10 A2.5 2.5 0 1 0 12.5 10 A2.5 2.5 0 1 0 7.5 10",
        ["aspect"] = "M4.49 3.6 H15.51 Q18.25 3.6 18.25 6.34 V13.66 Q18.25 16.4 15.51 16.4 H4.49 Q1.75 16.4 1.75 13.66 V6.34 Q1.75 3.6 4.49 3.6 Z M4.8 9.25 V6.75 H8.35 M11.65 13.25 H15.2 V10.75",
        ["\uE8C6"] = "M3.5 14.5 A2.5 2.5 0 1 0 8.5 14.5 A2.5 2.5 0 1 0 3.5 14.5 M11.5 14.5 A2.5 2.5 0 1 0 16.5 14.5 A2.5 2.5 0 1 0 11.5 14.5 M7.6 12.6 L14 3.5 M12.4 12.6 L6 3.5",
        ["\uE70F"] = "M12.5 4.5 L15.5 7.5 8 15 H5 V12 Z M11 6 L14 9",
        ["\uE91B"] = "M5 4 H15 Q17 4 17 6 V14 Q17 16 15 16 H5 Q3 16 3 14 V6 Q3 4 5 4 Z M6.2 8.5 A1.3 1.3 0 1 0 8.8 8.5 A1.3 1.3 0 1 0 6.2 8.5 M3.5 14.5 L7.5 10.5 10.5 13.5 12.5 11.5 16.5 15.5",
        ["repeat"] = "M2.35 9 V8 Q2.35 5.1 5.5 5.1 H16.4 M13.4 2.1 L16.4 5.1 13.4 8.1 M17.65 11 V12 Q17.65 14.9 14.5 14.9 H3.6 M6.6 11.9 L3.6 14.9 6.6 17.9",
        ["media"] = "M5,6 H15 Q18,6 18,9 V15 Q18,18 15,18 H5 Q2,18 2,15 V9 Q2,6 5,6 Z M6,3.5 H17.5 Q20.5,3.5 20.5,6.5 V14 M8.5,10 L12,12 L8.5,14 Z",
        ["titles"] = "M4,7 V5 Q4,4 5,4 H17 Q18,4 18,5 V7 M11,4 V18 M8,18 H14",
        ["captions"] = "M5.5,4 H16.5 Q20,4 20,7.5 V14.5 Q20,18 16.5,18 H5.5 Q2,18 2,14.5 V7.5 Q2,4 5.5,4 Z M5.4,10.25 H9.6 M13,10.25 H16.6 M5.4,13.8 H11 M14,13.8 H16.6",
        ["sound"] = "M3,9 V13 M7,6 V16 M11,3 V19 M15,7.5 V14.5 M19,9.5 V12.5",
        ["sparkle"] = "M10,3.5 C10.6,6.8 13.2,9.4 16.5,10 C13.2,10.6 10.6,13.2 10,16.5 C9.4,13.2 6.8,10.6 3.5,10 C6.8,9.4 9.4,6.8 10,3.5 Z",
        ["layers"] = "M10,3.5 L17,7.3 L10,11.1 L3,7.3 Z M3,11.2 L10,15 L17,11.2",
        ["projects"] = "M1.7,6 L10,2 L18.3,6 L10,10 Z M2.2,10.25 L10,14.05 L17.8,10.25 M3,14.7 L10,18.1 L17,14.7",
        ["folder"] = "M3,6.5 Q3,5 4.5,5 H7.7 L9.3,6.8 H15.5 Q17,6.8 17,8.3 V14.5 Q17,16 15.5,16 H4.5 Q3,16 3,14.5 Z",
        ["sidebar"] = "M4.4,3.4 H15.6 Q18.35,3.4 18.35,6.15 V13.85 Q18.35,16.6 15.6,16.6 H4.4 Q1.65,16.6 1.65,13.85 V6.15 Q1.65,3.4 4.4,3.4 Z M6.85,3.85 V16.15",
        ["sideRight"] = "M4.4,3.4 H15.6 Q18.35,3.4 18.35,6.15 V13.85 Q18.35,16.6 15.6,16.6 H4.4 Q1.65,16.6 1.65,13.85 V6.15 Q1.65,3.4 4.4,3.4 Z M13.15,3.85 V16.15",
        ["trash"] = "M4,6 H16 M8,6 V4.5 H12 V6 M5.5,6 L6.2,15.5 H13.8 L14.5,6",
        ["bookmark"] = "M5.5,3.5 H14.5 V16.5 L10,13 L5.5,16.5 Z",
        ["plus"] = "M10,4 V16 M4,10 H16",
        ["minus"] = "M4,10 H16",
        ["undo"] = "M7,5 L3.5,8.5 L7,12 M4,8.5 H11.5 A4,4 0 0 1 11.5,16.5 H9",
        ["redo"] = "M13,5 L16.5,8.5 L13,12 M16,8.5 H8.5 A4,4 0 0 0 8.5,16.5 H11",
        ["left"] = "M12.3,5 L7.3,10 L12.3,15",
        ["right"] = "M7.7,5 L12.7,10 L7.7,15",
        ["down"] = "M5.4,7.8 L10,12.2 L14.6,7.8",
        ["up"] = "M5.4,12.2 L10,7.8 L14.6,12.2",
        ["grid"] = "M7.1,2 V18 M12.9,2 V18 M2,7.1 H18 M2,12.9 H18",
        ["crop"] = "M4.95,1.3 V12.85 Q4.95,15.05 7.15,15.05 H18.7 M1.3,4.95 H2.05 M8,4.95 H12.85 Q15.05,4.95 15.05,7.15 V12 M15.05,18.2 V18.7",
        ["export"] = "M4.5,15.5 L15,5 M6.5,5 H15 V13.5",
        ["play"] = "M4.9,4.66 Q4.9,1.47 7.41,3.23 L16.14,8.32 Q18.85,10 16.14,11.68 L7.41,16.77 Q4.9,18.53 4.9,15.34 Z",
        ["pause"] = "M4.4,3.3 H8.05 V16.7 H4.4 Z M11.95,3.3 H15.6 V16.7 H11.95 Z",
        ["next"] = "M2.9,5.92 Q2.9,3.48 4.82,4.82 L11.5,8.7 Q13.57,10 11.5,11.3 L4.82,15.18 Q2.9,16.52 2.9,14.08 Z M14.3,4.1 H16.65 V15.9 H14.3 Z",
        ["previous"] = "M17.1,5.92 Q17.1,3.48 15.18,4.82 L8.5,8.7 Q6.43,10 8.5,11.3 L15.18,15.18 Q17.1,16.52 17.1,14.08 Z M5.7,4.1 H3.35 V15.9 H5.7 Z",
        ["expand"] = "M11.5,4 H16 V8.5 M16,4 L11,9 M8.5,16 H4 V11.5 M4,16 L9,11",
        ["wave"] = "M3,8.5 V11.5 M6,6 V14 M9,3.5 V16.5 M12,7 V13 M15,5 V15 M17.5,8.5 V11.5",
        ["eye"] = "M2.5,10 Q10,2 17.5,10 Q10,18 2.5,10 M7.8,10 A2.2,2.2 0 1 0 12.2,10 A2.2,2.2 0 1 0 7.8,10",
        ["eyeOff"] = "M2.5,10 Q10,2 17.5,10 Q10,18 2.5,10 M4,16 L16,4",
        ["sliders"] = "M1.65,5.65 H3.8 M9.4,5.65 H18.35 M1.65,14.35 H10.6 M16.2,14.35 H18.35 M3.8,5.65 A2.8,2.8 0 1 0 9.4,5.65 A2.8,2.8 0 1 0 3.8,5.65 M10.6,14.35 A2.8,2.8 0 1 0 16.2,14.35 A2.8,2.8 0 1 0 10.6,14.35",
        ["fit"] = "M3.5,5 V15 M16.5,5 V15 M6.5,10 H13.5 M8.5,8 L6.5,10 L8.5,12 M11.5,8 L13.5,10 L11.5,12",
        ["magnet"] = "M3.5,4.5 Q3.5,3.5 4.5,3.5 H7.5 Q8.5,3.5 8.5,4.5 V10.5 A1.5,1.5 0 0 0 11.5,10.5 V4.5 Q11.5,3.5 12.5,3.5 H15.5 Q16.5,3.5 16.5,4.5 V10.5 A6.5,6.5 0 0 1 3.5,10.5 Z M3.5,7 H8.5 M11.5,7 H16.5",
        ["subtitle"] = "M4.5,4.5 H15.5 Q17.5,4.5 17.5,6.5 V13.5 Q17.5,15.5 15.5,15.5 H4.5 Q2.5,15.5 2.5,13.5 V6.5 Q2.5,4.5 4.5,4.5 Z M6,11.5 H10 M12,11.5 H14 M6,8.5 H14",
        ["trimLeft"] = "M16.5,3 H12.5 V17 H16.5 M8.5,3 H8 M4.5,3 H4 M5,6 V6.3 M5,9.8 V10.2 M5,13.7 V14 M4,17 H4.5 M8,17 H8.5",
        ["trimRight"] = "M3.5,3 H7.5 V17 H3.5 M11.5,3 H12 M15.5,3 H16 M15,6 V6.3 M15,9.8 V10.2 M15,13.7 V14 M16,17 H15.5 M12,17 H11.5",
        ["split"] = "M3.5,3 H7.5 V17 H3.5 M16.5,3 H12.5 V17 H16.5",
        ["hand"] = "M5,10 V6 A1.2,1.2 0 0 1 7.4,6 V9 M7.4,7 V3.9 A1.25,1.25 0 1 1 9.9,3.9 V9 M9.9,6 V3 A1.3,1.3 0 0 1 12.5,3 V9 M12.5,6 V4.4 A1.3,1.3 0 0 1 15.1,4.4 V10 M15.1,8 V6.5 A1.2,1.2 0 0 1 17.5,6.5 V11.8 Q17,18 12,18 H10 Q7.2,18 5.5,15.5 L2,10.3 Q1.5,8.3 3.5,8.5 L6,11.3",
        ["copy"] = "M4,13 H3 Q2,13 2,11 V4 Q2,2 4,2 H11 Q13,2 13,4 V5 M8,7 H16 Q18,7 18,9 V16 Q18,18 16,18 H8 Q6,18 6,16 V9 Q6,7 8,7 Z M9.5,12.5 H14.5 M12,10 V15",
        ["marquee"] = "M2.5,6 V3 H5.5 M9,3 H12 M15.5,3 H18 V6 M2.5,9 V12 M18,9 V10 M2.5,15 V17.5 H5.5 M9,17.5 H10 M10,9 L18,13 L14.8,14.1 L17,17.1 L15.2,18.5 L13,15.3 L11.4,17.6 Z",
        ["pointer"] = "M3.4,2.8 L16,9.1 L10.9,10.6 L14.5,15.8 L12.1,17.5 L8.5,12.2 L5.6,16.5 Z"
    };

    private static FrameworkElement Mark(string key, double size = 16, uint tone = Text)
        => Mark(key,size,tone,out _);

    private static FrameworkElement Mark(string key,double size,uint tone,out Shape? outline)
    {
        outline=null;
        if (!LineIcons.TryGetValue(key, out var data)) return Symbol(key, size, tone);
        double units = key is "titles" or "media" or "sound" or "captions" ? 22 : 20;
        var shape = (InkPath)Microsoft.UI.Xaml.Markup.XamlReader.Load($"<Path xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' Data='{data}'/>");
        outline=shape;
        var brush = ForegroundInk(tone);
        if (key is "play" or "pause" or "next" or "previous") shape.Fill = brush;
        else
        {
            shape.Stroke = brush;
            shape.StrokeThickness = Math.Max(1.5, 1.22 * units / size);
            shape.StrokeLineJoin = PenLineJoin.Round;
            shape.StrokeStartLineCap = shape.StrokeEndLineCap = PenLineCap.Round;
            if (key is "layers" or "projects" or "folder" or "sparkle" or "pointer" or "sidebar" or "sideRight")
                shape.Fill = ColorOf(tone, 32);
        }
        var canvas = new Canvas { Width = units, Height = units, UseLayoutRounding=false };
        canvas.Children.Add(shape);
        return new Viewbox { Width = size, Height = size, Child = canvas, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center };
    }
    private static Button Glyph(string icon, string title, Action run, double size = 16, double side = 29, uint color = Text, uint? fill = null) =>
        ActionKey(Mark(icon, size, color), title, run, side, side, fill, 7);
    private static Button Labeled(string icon, string label, string hint, Action run, double width = 0, double height = 30,
        uint color = Text, uint? fill = null, double iconSize = 15, double font = 12)
    {
        var row = Rail(5);
        if (icon != "") row.Children.Add(Mark(icon, iconSize, color));
        row.Children.Add(Copy(label, font, color, 590));
        return ActionKey(row, hint, run, width, height, fill, 8);
    }
}

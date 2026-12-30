using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Windows.UI.Text;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private const uint White = 0xFFFFFF, Paper = 0xEDEDEE, Text = 0x191B22, Sub = 0x646B79,
        Faint = 0xE6E6E8, AccentBlue = 0x2D5EBE, Tint = 0xEBF1FC;
    private static Color Paint(uint hex, byte a = 255) => Color.FromArgb(a, (byte)(hex >> 16), (byte)(hex >> 8), (byte)hex);
    private static readonly Dictionary<(uint Color, byte Alpha), SolidColorBrush> Brushes = [];
    private static bool _night;
    private static uint Palette(uint hex) => !_night ? hex : hex switch
    {
        Chrome => 0x1E1F23u,
        Desk => 0x151619u,
        Text => 0xF2F3F5u,
        Sub => 0xA8B0BEu,
        Faint => 0x32353Du,
        Well or Paper => 0x2C2E35u,
        Tint => 0x1F3557u,
        0xE9EDF4 => 0x3B3E47u,
        0xF6F7F9 => 0x24262Cu,
        0xF0F2F5 => 0x2C2F36u,
        0xECEEF2 => 0x31343Cu,
        0xD9EFE9 => 0x1E4B40u,
        0x286A5B => 0x95FFE2u,
        0xFBFBFC => 0x1B1C20u,
        _ => hex
    };
    private static SolidColorBrush ColorOf(uint hex, byte a = 255)
    {
        if (!Brushes.TryGetValue((hex, a), out var brush))
            Brushes[(hex, a)] = brush = new(Paint(Palette(hex), a));
        return brush;
    }

    private static readonly FontFamily StudioFont = new("Segoe UI Variable Text, Microsoft YaHei UI");
    private static TextBlock Copy(string text, double size = 13, uint color = Text, ushort weight = 450) => new()
    {
        Text = text,
        FontSize = size,
        Foreground = ColorOf(color),
        FontWeight = new FontWeight { Weight = weight },
        FontFamily = StudioFont,
        VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis,
        TextWrapping = TextWrapping.NoWrap,
        IsHitTestVisible = false,
        IsTextScaleFactorEnabled = false
    };

    private static FontIcon Symbol(string glyph, double size = 16, uint color = Text) => new()
    {
        Glyph = glyph,
        FontFamily = new FontFamily("Segoe Fluent Icons"),
        FontSize = size,
        Foreground = ColorOf(color),
        IsHitTestVisible = false,
        VerticalAlignment = VerticalAlignment.Center
    };

    private static StackPanel Rail(double gap = 0, bool vertical = false) => new()
    {
        Orientation = vertical ? Orientation.Vertical : Orientation.Horizontal,
        Spacing = gap,
        VerticalAlignment = vertical ? VerticalAlignment.Top : VerticalAlignment.Center
    };

    private static Grid Matrix(double[]? columns = null, double[]? rows = null)
    {
        var grid = new Grid();
        static GridLength Units(double x) => x == 0 ? GridLength.Auto : x < 0 ?
            new GridLength(-x, GridUnitType.Star) : new GridLength(x);
        if (columns != null) foreach (double width in columns) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = Units(width) });
        if (rows != null) foreach (double height in rows) grid.RowDefinitions.Add(new RowDefinition { Height = Units(height) });
        return grid;
    }

    private static T Put<T>(Grid grid, T item, int column = 0, int row = 0) where T : FrameworkElement
    {
        Grid.SetColumn(item, column); Grid.SetRow(item, row);
        grid.Children.Add(item);
        return item;
    }

    private static T Pin<T>(Canvas host, T item, double left, double top) where T : FrameworkElement
    {
        Canvas.SetLeft(item, left); Canvas.SetTop(item, top);
        host.Children.Add(item);
        return item;
    }

    private static Border Tile(uint color, double radius = 0) => new()
    { Background = ColorOf(color), CornerRadius = new CornerRadius(radius) };
    private static Border Line(bool vertical = false) => new()
    { Background = ColorOf(Faint), Width = vertical ? 1 : double.NaN, Height = vertical ? 19 : 1 };

    private static Button ActionKey(UIElement face, string hint, Action run, double width = 32, double height = 32,
        uint? fill = null, double radius = 8)
    {
        var rest = fill.HasValue ? ColorOf(fill.Value) : ColorOf(Chrome, 0);
        var over = ColorOf(fill == AccentBlue ? 0x244E9Eu : fill == Text ? 0x343B49u : 0xE9EDF4u);
        var key = new Button
        {
            Style = (Style)Application.Current.Resources["BarButton"],
            Content = face,
            Height = height,
            Width = width <= 0 ? double.NaN : width,
            CornerRadius = new CornerRadius(radius),
            Background = rest,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = width <= 0 ? HorizontalAlignment.Stretch : HorizontalAlignment.Center
        };
        key.PointerEntered += (_, _) => key.Background = over;
        key.PointerExited += (_, _) => key.Background = rest;
        key.Click += (_, _) => run();
        if (hint != "")
        {
            AutomationProperties.SetName(key, hint);
            ToolTipService.SetToolTip(key, hint);
        }
        return key;
    }

    private static Button Tool(string glyph, string hint, Action run, double size = 16, double side = 32) =>
        ActionKey(Symbol(glyph, size), hint, run, side, side);

    private static Button Word(string label, string hint, Action run, double width, string? icon = null,
        bool primary = false, double height = 32, uint? fill = null)
    {
        var face = Rail(6);
        if (icon != null) face.Children.Add(Symbol(icon, 14, primary ? White : Text));
        face.Children.Add(Copy(label, 12.5, primary ? White : Text, 580));
        return ActionKey(face, hint, run, width, height, primary ? AccentBlue : fill);
    }

    private static Border Badge(string caption)
    {
        var badge = new Border
        {
            Background = ColorOf(0x121B2E, 182),
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(6, 2, 6, 2),
            Child = Copy(caption, 11, White, 600),
            IsHitTestVisible = false
        };
        return badge;
    }

    private static void Enable(Control control, bool enabled)
    {
        control.IsEnabled = enabled;
        control.Opacity = enabled ? 1 : .34;
    }

    private void Menu(Button anchor, IEnumerable<(string Label, Action Action)> options)
    {
        var flyout = new MenuFlyout();
        foreach (var (label, action) in options)
        {
            var item = new MenuFlyoutItem { Text = label };
            item.Click += (_, _) => { flyout.Hide(); action(); };
            flyout.Items.Add(item);
        }
        flyout.ShowAt(anchor);
    }

    private static string Stamp(long ticks, bool precise = false)
    {
        var time = BaiCut.Core.EditSession.Time(Math.Max(0, ticks));
        var stem = time.TotalHours >= 1 ? $"{(int)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}" :
            $"{time.Minutes:00}:{time.Seconds:00}";
        return precise ? stem + $".{time.Milliseconds / 10:00}" : stem;
    }
}

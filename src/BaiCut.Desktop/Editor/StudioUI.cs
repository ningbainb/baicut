using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Windows.UI.Text;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private const uint White = InterfaceStyle.Surface, Paper = 0xEDEDEE, Text = InterfaceStyle.Title,
        Sub = InterfaceStyle.Secondary, BodyInk = InterfaceStyle.Body, Faint = InterfaceStyle.Hairline,
        AccentBlue = InterfaceStyle.Focus, Tint = 0xE8EFF9, Raised = 0x01FFFFFF;
    private static Color Paint(uint hex, byte a = 255) => Color.FromArgb(a, (byte)(hex >> 16), (byte)(hex >> 8), (byte)hex);
    private static readonly Dictionary<(uint Color, byte Alpha), SolidColorBrush> Brushes = [];
    private static bool _night;
    private static uint Palette(uint hex) => !_night ? hex & 0xFFFFFF : hex switch
    {
        Chrome => InterfaceStyle.DarkSheet,
        Desk => 0x0A0A0Au,
        Text => InterfaceStyle.DarkTitle,
        BodyInk => InterfaceStyle.DarkBody,
        Sub => InterfaceStyle.DarkSecondary,
        Faint => InterfaceStyle.DarkHairline,
        Well or Paper => InterfaceStyle.DarkWell,
        Raised => InterfaceStyle.DarkRaised,
        // Light text on filled actions, a lighter accent for foregrounds.
        Blue => InterfaceStyle.DarkFill,
        AccentBlue => InterfaceStyle.DarkFocus,
        Tint => 0x233549u,
        0xE9EDF4 => 0x323337u,
        0xF6F7F9 or 0xF0F2F5 or 0xECEEF2 or 0xEBECEE => 0x2C2D31u,
        0xE9EBF8 or 0xD5DEEB => 0x29354Au,
        0xDBDBDE or 0xDDDEE1 or 0xDDE2EA => 0x3A3B3Fu,
        0xC3CAD3 or 0xC9D1DF => 0x45474Cu,
        0xD9EFE9 or 0xEDF8F2 => 0x16332Du,
        0xB8E4CB => 0x305546u,
        0x286A5B or 0x166534 or 0x1F4D34 => 0x95FFE2u,
        0xFEF2F2 => 0x391D22u,
        0xBC6117 => 0xFFC290u,
        0xFECACA => 0x694047u,
        0xBF3527 or 0xB5353C or 0xDC2626 or 0x991B1B => InterfaceStyle.DarkDanger,
        0xFBFBFC => 0x171719u,
        _ => hex
    };
    private static SolidColorBrush ColorOf(uint hex, byte a = 255)
    {
        if (!Brushes.TryGetValue((hex, a), out var brush))
            Brushes[(hex, a)] = brush = new(Paint(Palette(hex), a));
        return brush;
    }

    private ScrollViewer SheetBody(StackPanel panel)
    {
        // Leave the overlay scrollbar in the dialog gutter, outside text fields.
        const int gutter=InterfaceStyle.TileInset;
        return new ScrollViewer
        {
            MaxHeight=Math.Max(225, _root.ActualHeight - 204),
            Margin=new Thickness(0, 0, -gutter, 0),
            Content=new Border { Padding=new Thickness(0, 0, gutter, 0), Child=panel }
        };
    }

    private async Task<ContentDialogResult> ShowSheet(ContentDialog dialog)
    {
        // Popups live outside the workspace visual tree. Carry its theme
        // explicitly, including when the app differs from Windows.
        dialog.RequestedTheme = _root.RequestedTheme;
        dialog.FontFamily = InterfaceStyle.TextFace;
        // ContentDialog owns the dimmer and focus. Reveal only its fields.
        if(dialog.Content is FrameworkElement body)body.Loaded+=RevealFields;
        static void RevealFields(object sender,RoutedEventArgs args)
        {
            var page=(FrameworkElement)sender;
            page.Loaded-=RevealFields;
            InterfaceMotion.Page(page);
        }
#if BAICUT_DIAGNOSTICS
        _checkedSheet = dialog;
        try { return await dialog.ShowAsync(); }
        finally { _checkedSheet = null; }
#else
        return await dialog.ShowAsync();
#endif
    }

    private static readonly FontFamily StudioFont = InterfaceStyle.TextFace;
    private static SolidColorBrush ForegroundInk(uint color)=>ColorOf(color==Blue?AccentBlue:color);
    private static TextBlock Copy(string text, double size = 13, uint color = Text, ushort weight = 450) => new()
    {
        Text = text,
        FontSize = size,
        Foreground = ForegroundInk(color),
        FontWeight = new FontWeight { Weight = InterfaceStyle.Weight(weight) },
        FontFamily = StudioFont,
        VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis,
        TextWrapping = TextWrapping.NoWrap,
        IsHitTestVisible = false,
        IsTextScaleFactorEnabled = false
    };

    private static TextBlock ClockText(string text,double size,uint tone,ushort weight=500)
    {
        var label=Copy(text,size,tone,weight);
        Microsoft.UI.Xaml.Documents.Typography.SetNumeralAlignment(label,FontNumeralAlignment.Tabular);
        return label;
    }

    private static FontIcon Symbol(string glyph, double size = 16, uint color = Text) => new()
    {
        Glyph = glyph,
        FontFamily = InterfaceStyle.Symbols,
        FontSize = size,
        Foreground = ForegroundInk(color),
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
        uint? fill = null, double radius = InterfaceStyle.RowRadius)
    {
        // The template owns contact feedback. The base fill always belongs
        // to the command (including state changes while the pointer is over it).
        var wash = fill switch
        {
            AccentBlue or Blue => ColorOf(0x000000, 44),
            Text or 0x181C25 => ColorOf(White, 45),
            _ => ColorOf(Text, 31)
        };
        var key = new Button
        {
            Style = (Style)Application.Current.Resources["BarButton"],
            Content = face,
            Height = height,
            Width = width <= 0 ? double.NaN : width,
            CornerRadius = new CornerRadius(radius),
            Background = fill.HasValue ? ColorOf(fill.Value) : ColorOf(Chrome, 0),
            BorderBrush = wash,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = width <= 0 ? HorizontalAlignment.Stretch : HorizontalAlignment.Center
        };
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
        return ActionKey(face, hint, run, width, height, primary ? Blue : fill);
    }

    private static Grid ChoiceFace(string value)
    {
        var content=Matrix([-1,14]);
        content.Margin=new Thickness(9,0,7,0);
        Put(content,Copy(value,InterfaceStyle.Control,Text,550));
        Put(content,Mark("down",11.5,Sub),1).HorizontalAlignment=HorizontalAlignment.Right;
        return content;
    }

    private static Button Choice(string value,string hint,Action run,double width=0,double height=28,uint fill=Well)
    {
        var key=ActionKey(ChoiceFace(value),hint,run,width,height,fill,7);
        key.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        return key;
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
        var flyout = InterfaceMotion.Menu();
        foreach (var (label, action) in options)
        {
            var item = new MenuFlyoutItem { Text = label };
            item.Click += (_, _) => { flyout.Hide(); action(); };
            flyout.Items.Add(item);
        }
        var idle=anchor.Background;
        if(idle is SolidColorBrush { Color.A:0 } || ReferenceEquals(idle,ColorOf(Well)) || ReferenceEquals(idle,ColorOf(Chrome)))
        {
            var open=ColorOf(Text,26);
            flyout.Opened+=(_,_)=>{if(ReferenceEquals(anchor.Background,idle))anchor.Background=open;};
            flyout.Closed+=(_,_)=>{if(ReferenceEquals(anchor.Background,open))anchor.Background=idle;};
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

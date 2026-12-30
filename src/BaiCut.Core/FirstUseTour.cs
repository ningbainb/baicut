namespace BaiCut.Core;

public enum GuideKind { Permissions, Recorder, Editor }

// Stable target IDs mirror DogSC FirstUseTour. Text, visual anchors and storage are platform specific.
public sealed class FirstUseTour(GuideKind kind)
{
    private readonly string[] _targets = kind switch
    {
        GuideKind.Permissions => ["permission.screen", "permission.pointer", "permission.finish"],
        GuideKind.Recorder => ["recorder.source", "recorder.inputs", "recorder.save"],
        GuideKind.Editor => ["editor.library", "editor.canvasbar", "editor.inspector", "editor.timeline",
            "editor.cuts", "editor.export.preferences", "editor.export"],
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    public GuideKind Kind { get; } = kind;
    public int Index { get; private set; }
    public int Count => _targets.Length;
    public string Target => _targets[Index];
    public bool IsLast => Index == Count - 1;

    public bool Next()
    {
        if (IsLast) return false;
        Index++;
        return true;
    }

    public bool Back()
    {
        if (Index == 0) return false;
        Index--;
        return true;
    }

    // Prefer the side with the most space. Narrow layouts may need to overlap a wide target.
    public static (double Left, double Top) Place(double width, double height, double cardWidth, double cardHeight,
        double x, double y, double w, double h)
    {
        const double gap = 12, margin = 8;
        double left = x + (w - cardWidth) / 2, top = y + (h - cardHeight) / 2;
        double rightSpace = width - x - w, belowSpace = height - y - h;
        double horizontal = Math.Max(x, rightSpace) - cardWidth, vertical = Math.Max(y, belowSpace) - cardHeight;
        if (horizontal > vertical)
            left = rightSpace > x ? x + w + gap : x - cardWidth - gap;
        else
            top = belowSpace > y ? y + h + gap : y - cardHeight - gap;
        return (Math.Clamp(left, margin, Math.Max(margin, width - cardWidth - margin)),
            Math.Clamp(top, margin, Math.Max(margin, height - cardHeight - margin)));
    }
}

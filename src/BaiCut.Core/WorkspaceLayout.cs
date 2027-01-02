namespace BaiCut.Core;

// Corresponds to EditorWorkspaceLayout and EditorPanelLayout in DogSC 648c2d7.
// Keep the preferred sizes separate from the space available on this monitor.
public readonly record struct WorkspaceLayout(double Library, double Inspector, double Timeline)
{
    public const int Rail = 60;
    // Match the compact, scaled Mac work area while retaining readable Windows hit targets.
    public const int MinimumBoth = Rail + 220 + 240 + 402;
    public static double DisplayScale(double width) => Math.Clamp(width / 1560, .75, 1);
    public static int TitleHeight(double width) => Math.Max(40,(int)Math.Round(52 * DisplayScale(width)));
    public static WorkspaceLayout Fit(double width, double height, bool shelf, bool inspector,
        double? libraryWidth = null, double? inspectorWidth = null, double? timeline = null)
    {
        double pressure = Math.Round(Math.Clamp(Math.Max((1320 - width) / 240, (820 - height) / 220), 0, 1), 2);
        double Blend(double regular, double compact) => regular + (compact - regular) * pressure;
        double scale = DisplayScale(width);
        double minBin = Math.Max(220, Math.Round(251 * scale));
        double minDetails = Math.Round(320 * scale);
        double budget = Math.Max(0, width - 402 - Rail);
        double right = !inspector || shelf && width < MinimumBoth ? 0 :
            Math.Min(Math.Clamp(inspectorWidth ?? Math.Round(322 * scale),minDetails,480),budget - (shelf ? minBin : 0));
        double left = !shelf ? 0 : Math.Min(Math.Clamp(libraryWidth ?? Math.Round(316 * scale),minBin,480),budget - right);
        double room = Math.Max(0,height - TitleHeight(width));
        double cap = Math.Max(150,Math.Max(room - 338, Math.Min(302,room - 252)));
        double limit = Math.Max(room - Blend(320,260) - Blend(28,18),170);
        double compactLimit = Math.Max(Math.Min(limit,room * .44),Math.Min(cap,302));
        double requested = Math.Ceiling(timeline ?? Blend(300,228));
        return new(Math.Max(0,left), Math.Max(0,right),
            Math.Min(cap, Math.Min(requested, Blend(limit,compactLimit))));
    }
}

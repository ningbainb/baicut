using Microsoft.UI.Xaml.Media;

namespace BaiCut.Desktop;

// DogSC 648c2d7, EditorDesignTokens & AppTypography. Only window chrome uses
// these roles. Project typefaces and render colours belong to the media layer.
internal static class InterfaceStyle
{
    // AppLineIcon coordinates are in a 20-point square on both surfaces.
    internal const string Microphone="M7.5 5.5 A2.5 2.5 0 0 1 12.5 5.5 V9.5 A2.5 2.5 0 0 1 7.5 9.5 Z M5 10 A5 5 0 0 0 15 10 M10 15 V17";
    internal const string Speaker="M1.45 7.3 H5.65 L10 3.5 V16.5 L5.65 12.7 H1.45 Z";
    internal const string Volume=Speaker+" M13.35 7.4 Q15.55 10 13.35 12.6 M16 4.8 Q20.1 10 16 15.2";
    internal const string Silent=Speaker+" M13.5 7.7 L18 12.2 M18 7.7 L13.5 12.2";
    internal const string Camera="M4.5 5 H11.5 Q13.5 5 13.5 7 V13 Q13.5 15 11.5 15 H4.5 Q2.5 15 2.5 13 V7 Q2.5 5 4.5 5 Z M13.5 9 L17.5 6.5 V13.5 L13.5 11 Z";
    internal const string Keyboard="M4.5 5 H15.5 Q17.5 5 17.5 7 V13 Q17.5 15 15.5 15 H4.5 Q2.5 15 2.5 13 V7 Q2.5 5 4.5 5 Z M6 8.5 h.1 M9 8.5 h.1 M12 8.5 h.1 M15 8.5 h.1 M6.5 11.5 H13.5";

    internal const uint Surface=0xFFFFFF, Sheet=0xFCFCFC, DarkSheet=0x141414, DarkRaised=0x222222;
    internal const uint Title=0x181C24, DarkTitle=0xF4F6F9, Body=0x3C424B, DarkBody=0xCFD4DB;
    internal const uint Secondary=0x5B626D, DarkSecondary=0xAAB2BD, Mark=0x68717D, DarkMark=0x939DAA;
    internal const uint Action=0x155FC5, DarkFill=0x1A60BA, DarkAction=0x88C3FF, Focus=0x0953AD, DarkFocus=0x86C4FF;
    internal const uint Inverse=0x09182F, Danger=0xB6352C, DarkDanger=0xFF9388;
    internal const uint Well=0xEFEFEF, DarkWell=0x27272A, Hairline=0xE4E5E7, DarkHairline=0x333438;
    internal const int PageTitle=15, Heading=13, Control=12, Caption=11;
    internal const int RowRadius=9, GroupRadius=12, TileInset=12, Gap=8;
    internal static readonly FontFamily TextFace=new("Segoe UI Variable Text, Microsoft YaHei UI");
    internal static readonly FontFamily Symbols=new("Segoe Fluent Icons, Segoe MDL2 Assets");
    internal static ushort Weight(int weight)=>weight switch
    {
        <=450=>400, <=530=>500, <=590=>550, <=625=>600, <=675=>650, _=>700
    };
}

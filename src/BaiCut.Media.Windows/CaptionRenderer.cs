using System.ComponentModel;
using System.Runtime.InteropServices;
using BaiCut.Core;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Media.Editing;
using Windows.Storage;

namespace BaiCut.Media.Windows;

/// <summary>Rasterize text only when a cue changes. Both the preview and export use the
/// same typography, wrapping rules and placement. No video pixel readback is involved.</summary>
public sealed record CaptionFrame(FrameRect Box, byte[] Bgra);

public static partial class CaptionRenderer
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Bounds { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Header
    {
        public uint Bytes;
        public int Width, Height;
        public ushort Planes, Bits;
        public uint Compression, ImageSize;
        public int DensityX, DensityY;
        public uint Used, Important;
    }

    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint handle);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint handle);
    [DllImport("gdi32.dll")] private static extern int SetBkMode(nint dc, int mode);
    [DllImport("gdi32.dll")] private static extern uint SetTextColor(nint dc, uint color);
    [DllImport("gdi32.dll")]
    private static extern nint CreateDIBSection(nint dc, in Header header, uint usage,
        out nint data, nint section, uint offset);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    private static extern nint CreateFont(int height, int width, int angle, int orientation, int weight, uint italic,
        uint underline, uint strike, uint charset, uint precision, uint clip, uint quality, uint family, string face);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int DrawText(nint dc, string text, int length, ref Bounds box, uint flags);

    [DllImport("gdi32.dll")] private static extern int SetTextCharacterExtra(nint dc,int extra);
    // The four DogSC title faces use em-relative tracking. GDI and WinUI
    // consume the same typography, with Windows system font substitutions.
    public static (string Family,ushort Weight,int Tracking) Typeface(TitleFace face) => face switch
    {
        TitleFace.Bold=>("Segoe UI Black",900,-25),
        TitleFace.Spaced=>("Microsoft YaHei UI",600,240),
        TitleFace.Chapter=>("Consolas",700,20),
        TitleFace.Serif=>("SimSun",700,80),
        _=>("Microsoft YaHei UI",650,0)
    };

    public static CaptionFrame Draw(ClipText caption, CaptureSize size)
    {
        const uint style = 0x0001 | 0x0010 | 0x0800; // CENTER | WORDBREAK | NOPREFIX
        var text = caption.Value.Trim();
        var face=Typeface(caption.Face);
        bool transparent=caption.Face!=TitleFace.Label;
        if (text.Length == 0 || text.Length > 120 || text.Contains('\0')) throw new InvalidDataException("文字内容无效。");
        int pixels = Math.Max(8, (int)(Math.Min(size.Width / 1.5, size.Height) * (caption.Size switch { 1 => .071, 2 => .098, _ => .052 })));
        int maxWidth = Math.Max(16, (int)(size.Width * .88));
        int maxHeight = Math.Max(14, (int)(size.Height * .52));
        nint dc = CreateCompatibleDC(0);
        if (dc == 0) throw new Win32Exception();
        nint font = 0, originalFont = 0, dib = 0, oldDib = 0;
        try
        {
            Bounds bounds;
            int xPad, yPad;
            while (true)
            {
                xPad = Math.Max(2, pixels / 2);
                yPad = Math.Max(2, pixels / 5);
                SetTextCharacterExtra(dc,(int)Math.Round(pixels*face.Tracking*.001));
                font = CreateFont(-pixels, 0, 0, 0, face.Weight, 0, 0, 0, 1, 0, 0, 4, 0, face.Family);
                if (font == 0) throw new Win32Exception();
                originalFont = SelectObject(dc, font);
                bounds = new Bounds { Right = Math.Max(2, maxWidth - 2 * xPad) };
                if (DrawText(dc, text, text.Length, ref bounds, style | 0x400) == 0) throw new InvalidDataException("无法排版此文字。");
                if (bounds.Right + 2 * xPad <= maxWidth && bounds.Bottom + 2 * yPad <= maxHeight) break;
                if (pixels <= 6) throw new InvalidDataException("文字过长，请分成两个片段。");
                SelectObject(dc, originalFont);
                DeleteObject(font);
                font = 0;
                pixels = Math.Max(6, (int)(pixels * .88));
            }
            int width = (bounds.Right + 2 * xPad + 1) & ~1;
            int height = (bounds.Bottom + 2 * yPad + 1) & ~1;
            var header = new Header { Bytes = (uint)Marshal.SizeOf<Header>(), Width = width, Height = -height, Planes = 1, Bits = 32 };
            dib = CreateDIBSection(dc, header, 0, out var address, 0, 0);
            if (dib == 0 || address == 0) throw new Win32Exception();
            oldDib = SelectObject(dc, dib);
            int fill = caption.Color switch { 1 => 0xFAFAFC, 2 => 0x285CC1, 3 => 0xFFDA66, _ => 0x131721 };
            byte[] rgba = new byte[width*height*4];
            if(!transparent) MemoryMarshal.Cast<byte,int>(rgba.AsSpan()).Fill(fill);
            Marshal.Copy(rgba,0,address,rgba.Length);
            SetTextColor(dc, !transparent && caption.Color is 1 or 3 ? 0x251D19u : 0xFFFFFFu);
            SetBkMode(dc, 1);
            bounds = new Bounds { Left = xPad, Top = yPad, Right = width - xPad, Bottom = height };
            DrawText(dc, text, text.Length, ref bounds, style);
            Marshal.Copy(address,rgba,0,rgba.Length);
            if(transparent)
            {
                int ink=caption.Color switch {1=>0x191D25,2=>0x3977F2,3=>0xFFDA66,_=>0xFFFFFF};
                for(int p=0;p<rgba.Length;p+=4)
                {
                    int a=rgba[p+1];
                    rgba[p]=(byte)((ink&255)*a/255);
                    rgba[p+1]=(byte)(((ink>>8)&255)*a/255);
                    rgba[p+2]=(byte)((ink>>16)*a/255);
                    rgba[p+3]=(byte)a;
                }
            }
            else for(int p=3;p<rgba.Length;p+=4)rgba[p]=255;
            int gap = (int)Math.Min(size.Height * .065, Math.Max(0, (size.Height - height) / 2d));
            int y = caption.Placement switch { 0 => gap, 1 => (size.Height - height) / 2, _ => size.Height - height - gap };
            return new(new FrameRect((size.Width - width) / 2 & ~1, y & ~1, width, height), rgba);
        }
        finally
        {
            if (oldDib != 0) SelectObject(dc, oldDib);
            if (originalFont != 0) SelectObject(dc, originalFont);
            if (dib != 0) DeleteObject(dib);
            if (font != 0) DeleteObject(font);
            DeleteDC(dc);
        }
    }

    public static async Task Attach(MediaComposition sequence, EditSnapshot edit, CaptureSize size, List<string> temps,
        CancellationToken cancel)
    {
        if (!edit.Clips.Any(c => c.Caption != null)) return;
        var layer = new MediaOverlayLayer();
        var paths = new Dictionary<ClipText, (StorageFile File, FrameRect Box)>();
        for (int i = 0; i < edit.Clips.Count; i++)
        {
            var cue = edit.Clips[i].Caption;
            if (cue == null) continue;
            cancel.ThrowIfCancellationRequested();
            if (!paths.TryGetValue(cue, out var cached))
            {
                cached = await RenderTile(new(size,cue,null,"",""), () => Draw(cue,size), cue.Face==TitleFace.Label ? BitmapAlphaMode.Ignore:BitmapAlphaMode.Premultiplied, temps,cancel);
                paths.Add(cue, cached);
            }
            var r = cached.Box;
            var start = EditSession.Time(edit.At(i));
            var end = EditSession.Time(edit.At(i) + edit.Clips[i].Length);
            var clip = await MediaClip.CreateFromImageFileAsync(cached.File, end - start);
            layer.Overlays.Add(new MediaOverlay(clip, new Rect(r.X, r.Y, r.Width, r.Height), 1) { Delay = start, AudioEnabled = false });
        }
        sequence.OverlayLayers.Add(layer);
    }
}

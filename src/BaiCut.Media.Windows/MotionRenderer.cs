using System.ComponentModel;
using System.Runtime.InteropServices;
using BaiCut.Core;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Media.Editing;
using Windows.Storage;

namespace BaiCut.Media.Windows;

public static partial class CaptionRenderer
{
    public static CaptionFrame DrawCard(MotionCard card, int target)
    {
        card.Validate();
        if (card.HideDetail) card = card with { Detail = "" };
        int w = Math.Clamp((target + 1) & ~1, 284, 2160), h = (int)Math.Round(w * .347 / 2) * 2;
        int gap = (int)Math.Round(h * .158), chip = (int)Math.Round(h * .607);
        int left = card.Badge.Length == 0 ? gap : gap + chip + (int)(gap * .88);
        int center = h / 2;
        int split = card.Detail.Length == 0 ? h : (int)(h * .575);
        int pad = (int)(h * .05);
        nint dc = CreateCompatibleDC(0);
        if (dc == 0) throw new Win32Exception();
        nint dib = 0, original = 0;
        try
        {
            var header = new Header { Bytes = (uint)Marshal.SizeOf<Header>(), Width = w, Height = -h, Planes = 1, Bits = 32 };
            dib = CreateDIBSection(dc, header, 0, out var address, 0, 0);
            if (dib == 0 || address == 0) throw new Win32Exception();
            original = SelectObject(dc, dib);
            byte[] pixels = new byte[w * h * 4];
            Marshal.Copy(pixels, 0, address, pixels.Length);
            SetTextColor(dc, 0xFFFFFF); SetBkMode(dc, 1);

            void Paint(string text, int size, int bold, int x, int y1, int x2, int y2, bool centered = false)
            {
                if (text.Length == 0) return;
                const uint single = 0x0800 | 0x0020 | 0x0004;
                while (size > 0)
                {
                    nint font = CreateFont(-size, 0, 0, 0, bold, 0, 0, 0, 1, 0, 0, 4, 0, card.Font);
                    if (font == 0) throw new Win32Exception();
                    var old = SelectObject(dc, font);
                    try
                    {
                        var measure = new Bounds { Right = w };
                        DrawText(dc, text, text.Length, ref measure, single | 0x400);
                        if (measure.Right <= x2 - x && measure.Bottom <= y2 - y1 + pad || size <= 7)
                        {
                            var box = new Bounds { Left = x, Right = x2, Top = y1, Bottom = y2 };
                            DrawText(dc, text, text.Length, ref box, single | (centered ? 1u : 0u) | 0x8000);
                            break;
                        }
                    }
                    finally { SelectObject(dc, old); DeleteObject(font); }
                    size = Math.Max(7, (int)(size * .89));
                }
            }
            if (card.Badge.Length > 0) Paint(card.Badge, (int)(h * .287), 750, gap, center - chip / 2, gap + chip, center + chip / 2, true);
            Paint(card.Title, (int)(h * .30), card.Bold ? 740 : 440, left, card.Detail.Length == 0 ? 0 : (int)(h * .14), w - gap, split);
            if (card.Detail.Length > 0) Paint(card.Detail, (int)(h * .18), 500, left, split, w - gap, h - (int)(h * .15));
            Marshal.Copy(address, pixels, 0, pixels.Length);

            static double Round(int x, int y, int width, int height, double r)
            {
                double dx = Math.Max(0, r - Math.Min(x + .5, width - x - .5));
                double dy = Math.Max(0, r - Math.Min(y + .5, height - y - .5));
                return Math.Clamp(r + .5 - Math.Sqrt(dx * dx + dy * dy), 0, 1);
            }
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int pos = (y * w + x) * 4;
                    double alpha = Round(x, y, w, h, h * .17);
                    bool number = card.Badge.Length > 0 && x < left;
                    double inset = number ? Round(x - gap, y - (center - chip / 2), chip, chip, h * .136) : 0;
                    double ink = pixels[pos + 1] / 255d * (number || y < split ? 1 : .66);
                    uint fg = number ? 0xFFFFFFu : card.Ink;
                    for (int channel = 0; channel < 3; channel++)
                    {
                        int bit = channel * 8;
                        double back = ((card.Fill >> bit) & 255) * (1 - inset) + ((card.Accent >> bit) & 255) * inset;
                        pixels[pos + channel] = (byte)Math.Round(alpha * (back * (1 - ink) + ((fg >> bit) & 255) * ink));
                    }
                    pixels[pos + 3] = (byte)Math.Round(alpha * 255);
                }
            return new(new(0, 0, w, h), pixels);
        }
        finally { if (original != 0) SelectObject(dc, original); if (dib != 0) DeleteObject(dib); DeleteDC(dc); }
    }

    private const long CardStep = 3000;
    public static CaptureSize ArtSize(LayerClip item,CaptureSize frame)
    {
        var aspect=item.Card!.Art!.Aspect;
        if(aspect==0)aspect=frame.Width/(double)frame.Height;
        double width=Math.Min(frame.Width*item.Scale/100d,frame.Height*aspect);
        return new(Math.Max(2,(int)Math.Round(width)),Math.Max(2,(int)Math.Round(width/aspect)));
    }

    public static CaptionPose CardPose(LayerClip item, long time, CaptureSize frame)
    {
        int w = Math.Max(4, (int)Math.Round(frame.Width * item.Scale * .005) * 2);
        int h = Math.Max(2, (int)Math.Round(w * .347 / 2) * 2);
        if(item.Card!.Art!=null)
        {
            var dimensions=ArtSize(item,frame);w=dimensions.Width;h=dimensions.Height;
        }
        double x = frame.Width * item.Left / 100d, y = frame.Height * item.Top / 100d;
        if(item.Animation!=null)
        {
            var rect=new FrameRect((int)Math.Round(x-w*.5),(int)Math.Round(y-h*.5),w,h);
            var pose=item.Animation.At(item,time,frame,rect);
            return new(pose.Box,pose.Opacity);
        }
        var intro = item.Card!.Intro;
        double p = intro == CardIntro.None ? 1 : Math.Clamp((Math.Max(0, time - item.Start + item.Offset) / CardStep + 1) / 12d, 0, 1);
        double ease = Math.Pow(1 - p, 3);
        if (intro == CardIntro.Rise) y += ease * h * .42;
        if (intro == CardIntro.Pop)
        {
            double scale = 1 - .42 * ease + .08 * Math.Sin(Math.PI * p);
            w = Math.Max(4, (int)Math.Round(w * scale / 2) * 2); h = Math.Max(2, (int)Math.Round(h * scale / 2) * 2);
        }
        return new(new((int)Math.Round(Math.Clamp(x - w * .5, 0, Math.Max(0, frame.Width - w))),
            (int)Math.Round(Math.Clamp(y - h * .5, 0, Math.Max(0, frame.Height - h))), w, h), Math.Min(1, p * 1.65) * item.Opacity / 100);
    }

    public static async Task AttachCards(MediaComposition sequence, EditSnapshot state, CaptureSize size, List<string> temps, CancellationToken token)
    {
        foreach (var item in state.Layers)
        {
            if (item.Card is not { } card || item.Start >= state.Duration || item.Opacity <= 0) continue;
            token.ThrowIfCancellationRequested();
            if(card.Art!=null)
            {
                var tileLayer=new MediaOverlayLayer(EffectBridge.Portrait(new(item,size.Width,size.Height,null)));
                var timed=MediaClip.CreateFromColor(global::Windows.UI.Color.FromArgb(0,0,0,0),EditSession.Time(Math.Min(item.Length,state.Duration-item.Start)));
                tileLayer.Overlays.Add(new MediaOverlay(timed,new Rect(0,0,2,2),1){Delay=EditSession.Time(item.Start),AudioEnabled=false});
                sequence.OverlayLayers.Add(tileLayer);
                continue;
            }
            var frame = await Task.Run(() => DrawCard(card, Math.Max(600, size.Width * item.Scale / 100)), token);
            var path = Path.Combine(Path.GetTempPath(), "BaiCut-" + Guid.NewGuid().ToString("N") + ".png");
            using (var stream = File.Open(path, FileMode.CreateNew, FileAccess.ReadWrite))
            using (var random = stream.AsRandomAccessStream())
            {
                temps.Add(path);
                var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, random);
                encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, (uint)frame.Box.Width,
                    (uint)frame.Box.Height, 96, 96, frame.Bgra);
                await encoder.FlushAsync();
            }
            var image = await StorageFile.GetFileFromPathAsync(path);
            var layer = new MediaOverlayLayer();
            long end = Math.Min(state.Duration, item.Start + item.Length);
            for (long at = item.Start; at < end;)
            {
                token.ThrowIfCancellationRequested();
                var pose = CardPose(item, at, size);
                long relative = at - item.Start + item.Offset;
                var next = card.Intro == CardIntro.None || relative >= 11 * CardStep ? end : Math.Min(end, at + CardStep - relative % CardStep);
                if(item.Animation is { } animation)next=Math.Min(end,animation.At(item,at,size,pose.Box).Next);
                if (end - next < 1000) next = end;
                if(pose.Opacity<=0 || pose.Box.X>=size.Width || pose.Box.Y>=size.Height ||
                    pose.Box.X+pose.Box.Width<=0 || pose.Box.Y+pose.Box.Height<=0){at=next;continue;}
                var begin = EditSession.Time(at);
                var clip = await MediaClip.CreateFromImageFileAsync(image, EditSession.Time(next) - begin);
                var r = pose.Box;
                layer.Overlays.Add(new MediaOverlay(clip, new Rect(r.X, r.Y, r.Width, r.Height), pose.Opacity) { Delay = begin, AudioEnabled = false });
                at = next;
            }
            if(layer.Overlays.Count!=0) sequence.OverlayLayers.Add(layer);
        }
    }
}

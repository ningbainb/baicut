using System.Numerics;
using BaiCut.Core;
using Vortice.Direct2D1;
using Vortice.Mathematics;

namespace BaiCut.Media.Windows;

internal sealed partial class PointerEffect
{
    private ID2D1PathGeometry? _hand;
    private ID2D1SolidColorBrush? _effect;
    private int _effectIndex = -1;

    private ID2D1PathGeometry MakeHand()
    {
        // The index finger, not the bounding box, is the click hotspot.
        var shape = _factory!.CreatePathGeometry();
        using var sink = shape.Open();
        sink.BeginFigure(new Vector2(0, 0), FigureBegin.Filled);
        ReadOnlySpan<Vector2> corners = [
            new(2,.5f),new(3,2),new(3,12),new(4,10),new(7,10),new(9,12),new(10,14),new(11,12),new(14,12),
            new(16,14),new(16,16),new(17,15),new(19,15),new(21,17),new(21,23),new(18,31),
            new(18,34),new(0,34),new(-1,30),new(-10,20),new(-10,18),new(-8,16),new(-6,16),
            new(-3,19),new(-3,3),new(-2,1)];
        foreach (var p in corners) sink.AddLine(p);
        sink.EndFigure(FigureEnd.Closed);
        sink.Close();
        return shape;
    }

    private void DrawPointer(ID2D1DeviceContext dc, PointerLook style, CameraFrame pose, float x, float y, float unit)
    {
        var shape = pose.Shape;
        var pointer = shape is CursorShape.Arrow or CursorShape.Auto or CursorShape.Hand;
        var transform = Matrix3x2.CreateScale(unit);
        if (pointer) transform *= Matrix3x2.CreateRotation((float)pose.Angle);
        var border = style.Ink == 1 ? _ink! : _paper!;
        var fill = style.Ink == 1 ? _paper! : style.Ink == 2 ? _tint! : _ink!;
        if (pointer)
        {
            var geometry = shape == CursorShape.Hand ? _hand! : _cursor!;
            dc.Transform = transform * Matrix3x2.CreateTranslation(x + unit, y + 2.3f * unit);
            dc.DrawGeometry(geometry, _shade!, 4.5f);
            dc.Transform = transform * Matrix3x2.CreateTranslation(x, y);
            dc.DrawGeometry(geometry, border, 3.2f);
            dc.FillGeometry(geometry, fill);
            if (shape == CursorShape.Hand)
                for (int i = 3; i < 16; i += 6) dc.DrawLine(new(i, 16), new(i, 22), border, 1.1f);
        }
        else
        {
            dc.Transform = transform * Matrix3x2.CreateTranslation(x, y);
            if (shape == CursorShape.Dot)
            {
                var dot = new Ellipse(Vector2.Zero, 10, 10);
                dc.FillEllipse(dot, fill); dc.DrawEllipse(dot, border, 2.5f);
            }
            else
            {
                DrawSymbol(dc, shape, border, 5.4f);
                DrawSymbol(dc, shape, fill, 2.5f);
            }
        }
        dc.Transform = Matrix3x2.Identity;
    }

    private static void DrawSymbol(ID2D1DeviceContext dc, CursorShape shape, ID2D1SolidColorBrush paint, float width)
    {
        void Stroke(float x, float y, float endX, float endY) => dc.DrawLine(new(x, y), new(endX, endY), paint, width);
        void DoubleArrow(float dx, float dy)
        {
            Vector2 end = new(15 * dx, 15 * dy);
            Vector2 wing = new(-dy * 5, dx * 5);
            dc.DrawLine(-end, end, paint, width);
            for (int sign = -1; sign <= 1; sign += 2)
            {
                var shoulder = sign * .62f * end;
                dc.DrawLine(sign * end, shoulder + wing, paint, width);
                dc.DrawLine(sign * end, shoulder - wing, paint, width);
            }
        }
        switch (shape)
        {
            case CursorShape.Text:
                Stroke(0, -14, 0, 14);
                Stroke(-6, -15, 0, -13); Stroke(0, -13, 6, -15);
                Stroke(-6, 15, 0, 13); Stroke(0, 13, 6, 15);
                break;
            case CursorShape.Cross:
                Stroke(-16, 0, -3, 0); Stroke(3, 0, 16, 0); Stroke(0, -16, 0, -3); Stroke(0, 3, 0, 16);
                break;
            case CursorShape.Prohibited:
                dc.DrawEllipse(new(Vector2.Zero, 13, 13), paint, width);
                Stroke(-9, -9, 9, 9); break;
            case CursorShape.Horizontal: DoubleArrow(1, 0); break;
            case CursorShape.Vertical: DoubleArrow(0, 1); break;
            case CursorShape.DiagonalDown: DoubleArrow(.71f, .71f); break;
            case CursorShape.DiagonalUp: DoubleArrow(.71f, -.71f); break;
            case CursorShape.Move: DoubleArrow(1, 0); DoubleArrow(0, 1); break;
        }
    }

    // Timing and geometry follow DogSC CursorRenderGeometry (MIT, f57b469).
    // Approximate soft light with nested GPU primitives instead of readback or a full-frame blur.
    private void DrawFeedback(ID2D1DeviceContext dc, PointerLook style, CameraFrame pose, float w, float h, float unit)
    {
        if (_effect == null || _effectIndex != style.RingInk)
        {
            _effect?.Dispose();
            _effect = dc.CreateSolidColorBrush(style.RingInk switch
            {
                1 => new Color4(.1f, .41f, .98f, 1),
                2 => new Color4(.98f, .28f, .38f, 1),
                3 => new Color4(.1f, .79f, .5f, 1),
                4 => new Color4(1, 1, 1, 1),
                _ => new Color4(237 / 255f, 166 / 255f, 71 / 255f, 1)
            });
            _effectIndex = style.RingInk;
        }
        var paint = _effect;
        float p = (float)pose.Ring, height = 34 * unit * style.RingSize / 100f, amount = style.RingOpacity / 100f;
        var center = new Vector2(w * (float)pose.RingX, h * (float)pose.RingY);
        void Circle(float diameter, float opacity, float line = 0)
        {
            if (opacity <= 0 || diameter <= 0) return;
            paint.Opacity = amount * opacity;
            float r = height * diameter * .5f;
            var disk = new Ellipse(center, r, r);
            if (line > 0) dc.DrawEllipse(disk, paint, Math.Max(1.2f, line * height));
            else dc.FillEllipse(disk, paint);
        }
        switch (style.Feedback)
        {
            case ClickFeedback.Ripple:
                float span = .45f + 1.45f * (1 - MathF.Pow(1 - p, 3));
                float opacity = .95f * (1 - MathF.Pow(p, 1.3f));
                Circle(span, .13f * opacity, .17f - .095f * p);
                Circle(span, opacity, .075f - .04f * p);
                if (p < .35f) Circle(.28f * (1 - p / .35f), .85f * (1 - p / .35f));
                break;
            case ClickFeedback.Glow:
                float bloom = Math.Min(p / .18f, 1), fade = Math.Max(0, (p - .18f) / .82f);
                float size = .75f + .5f * (1 - (1 - bloom) * (1 - bloom)) + .55f * fade;
                float alpha = .78f * bloom * (1 - MathF.Pow(fade, 1.4f));
                for (int i = 11; i > 0; i--) Circle(size * (i / 8f), alpha * .17f);
                break;
            case ClickFeedback.Pulse:
                Circle(.5f + 1.25f * (1 - MathF.Pow(1 - p, 2.5f)), .9f * (1 - p), .065f);
                if (p < .55f) Circle(.25f + .45f * MathF.Sin(p / .55f * MathF.PI), .55f * (1 - p / .55f));
                break;
            case ClickFeedback.Burst:
                Circle(.35f - .18f * p, .95f * (1 - p * p));
                Circle(.45f + .55f * p, .55f * (1 - p), .035f);
                var distance = height * (.28f + .38f * (1 - (1 - p) * (1 - p)));
                var width = Math.Max(1.2f, height * .075f * (1 - p));
                paint.Opacity = amount * .85f * (1 - p);
                for (int i = 0; i < 8; i++)
                {
                    var angle = MathF.PI * i / 4;
                    var direction = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
                    dc.DrawLine(center + direction * distance, center + direction * (distance + width * 1.6f), paint, width);
                }
                break;
        }
    }
}

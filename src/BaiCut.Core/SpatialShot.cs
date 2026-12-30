using System.Numerics;

namespace BaiCut.Core;

// Port of DogSC ScreenMotion, ScreenProjection and ScreenExposure. Ticks
// live in the source, so splitting or trimming cannot restart the camera.
public enum SlideFrom { None, Bottom, Left, Right, Top }
public sealed record SpatialShot(long Start, long End, int Pitch = 9, int Yaw = -18, int Roll = -3,
    int Scale = 90, int Perspective = 65, int EnterMs = 600, int ExitMs = 500, int Shutter = 40,
    int X = 50, int Y = 50, bool Follow = false, bool DynamicTilt = false, SlideFrom Entrance = SlideFrom.None,
    LensEasing Easing = LensEasing.Cubic, int Vignette = 0, int Spotlight = 0, int Softness = 0)
{
    public static void Validate(SpatialShot[]? list)
    {
        if (list == null) return;
        if (list.Length is < 1 or > 1024) throw new InvalidDataException("3D 运镜数量无效。");
        long previous = long.MinValue;
        foreach (var s in list)
        {
            if (s == null || s.Start < -90000000000L || s.End > 90000000000L || s.Start >= s.End || s.Start < previous ||
                s.Pitch is < -75 or > 75 || s.Yaw is < -75 or > 75 || s.Roll is < -180 or > 180 ||
                s.Scale is < 20 or > 500 || s.Perspective is < 0 or > 200 || s.X is < 0 or > 100 || s.Y is < 0 or > 100 ||
                s.EnterMs is < 0 or > 60000 || s.ExitMs is < 0 or > 60000 || s.Shutter is < 0 or > 100 ||
                s.Vignette is < 0 or > 100 || s.Spotlight is < 0 or > 100 || s.Softness is < 0 or > 100 ||
                !Enum.IsDefined(s.Entrance) || !Enum.IsDefined(s.Easing))
                throw new InvalidDataException("屏幕 3D 的时间、角度或效果强度无效。");
            previous = s.End;
        }
    }

    public static SpatialShot? Active(SpatialShot[]? shots, long tick)
    {
        if (shots == null) return null;
        int lo = 0, hi = shots.Length;
        while (lo < hi)
        {
            int mid = (lo+hi)/2;
            if (shots[mid].Start <= tick) lo = mid+1;
            else hi = mid;
        }
        return lo > 0 && tick < shots[lo-1].End ? shots[lo-1] : null;
    }

    private float Ease(float x)
    {
        x = Math.Clamp(x, 0, 1);
        return Easing switch
        {
            LensEasing.Linear => x,
            LensEasing.Quintic => x*x*x*(x*(x*6-15)+10),
            LensEasing.Spring => 1 - MathF.Exp(-7*x) * (MathF.Cos(8*x)+.875f*MathF.Sin(8*x)) * (1-x*x),
            _ => x*x*(3-2*x)
        };
    }
    public SpatialPlane At(long tick, float aspect, Vector2 cursor)
    {
        float len = End - Start;
        float fit = Math.Min(1, len / Math.Max(1, (EnterMs+ExitMs)*90f));
        float enter = EnterMs==0 ? 1 : Ease((tick-Start)/(EnterMs*90f*fit));
        float exit = ExitMs==0 ? 1 : Ease((End-tick)/(ExitMs*90f*fit));
        float f = Math.Min(enter,exit);
        var mid = new Vector2(.5f);
        var anchor = new Vector2(X*.01f,Y*.01f);
        cursor = Vector2.Clamp(cursor,Vector2.Zero,Vector2.One);
        if (Follow) anchor = Vector2.Clamp(anchor+cursor-mid,Vector2.Zero,Vector2.One);
        float x = Pitch, y = Yaw;
        if (DynamicTilt)
        {
            x = Math.Clamp(x+(cursor.Y-.5f)*12,-75,75);
            y = Math.Clamp(y-(cursor.X-.5f)*16,-75,75);
        }
        float scale = 1+(Scale*.01f-1)*f;
        const float rad = MathF.PI/180;
        var (sx,cx) = MathF.SinCos(x*rad);
        var (sy,cy) = MathF.SinCos(y*rad);
        var (sz,cz) = MathF.SinCos(Roll*f*rad);
        // Interpolate the two columns before roll so a 180-degree turn
        // never collapses the quad. Corrections use the width/height ratio.
        float mix = Math.Clamp(f*Scale*.01f/scale,0,1);
        float xx=1+(cy-1)*mix, xy=sx*sy*mix, yy=1+(cx-1)*mix;
        var a = new Vector2(xx*cz,(xy*cz-yy*sz)/aspect)*scale;
        var b = new Vector2(xx*sz*aspect,xy*sz+yy*cz)*scale;
        float k = .005f*Perspective*mix/MathF.Max(1,aspect);
        var z = new Vector2(-sy*aspect,sx*cy)*k;
        var offset = Entrance switch
        {
            SlideFrom.Bottom => Vector2.UnitY, SlideFrom.Top => -Vector2.UnitY,
            SlideFrom.Left => -Vector2.UnitX, SlideFrom.Right => Vector2.UnitX, _ => Vector2.Zero
        };
        var center=Vector2.Lerp(anchor,mid,f)+offset*(1-enter)*1.15f;
        return new(a,b,z,center,anchor,Math.Clamp(f,0,1));
    }
}

public readonly record struct SpatialPlane(Vector2 A,Vector2 B,Vector2 Depth,Vector2 Center,Vector2 Pivot,float Weight)
{
    public Vector4 Inverse => new Vector4(B.Y,-A.Y,-B.X,A.X)/(A.X*B.Y-A.Y*B.X);
    public Vector2 Project(Vector2 uv)
    {
        var d=uv-Pivot;
        return Center+new Vector2(Vector2.Dot(A,d),Vector2.Dot(B,d))/Math.Max(.12f,1-Vector2.Dot(Depth,d));
    }
    public Vector2 Unproject(Vector2 point)
    {
        var inv=Inverse;
        var d=point-Center;
        var v=new Vector2(d.X*inv.X+d.Y*inv.Y,d.X*inv.Z+d.Y*inv.W);
        return Pivot+v/Math.Max(.12f,1+Vector2.Dot(Depth,v));
    }
}

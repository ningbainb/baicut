using System.Numerics;

namespace BaiCut.Core;

// Port of DogSC ScreenMotion, ScreenProjection and ScreenExposure. Ticks
// live in the source, so splitting or trimming cannot restart the camera.
public enum SlideFrom { None, Bottom, Left, Right, Top }
public sealed record SpatialCurve(float X1,float Y1,float X2,float Y2)
{
    public static readonly SpatialCurve Quadratic = new(.45f,0,.55f,1);
    public bool Valid() => X1 is >=0 and <=1 && Y1 is >=0 and <=1 && X2 is >=0 and <=1 && Y2 is >=0 and <=1;
}
public readonly record struct SpatialFrame(SpatialPlane Plane,float Shutter,float Spotlight,float Vignette,float Softness);
public sealed record SpatialShot(long Start, long End, int Pitch = 9, int Yaw = -18, int Roll = -3,
    int Scale = 90, int Perspective = 65, int EnterMs = 600, int ExitMs = 500, int Shutter = 40,
    int X = 50, int Y = 50, bool Follow = false, bool DynamicTilt = false, SlideFrom Entrance = SlideFrom.None,
    LensEasing Easing = LensEasing.Cubic, int Vignette = 0, int Spotlight = 0, int Softness = 0,
    bool SlowPush = false, SpatialCurve? Curve = null, float LeadOffset = 0, float ReturnOffset = 0,
    OpeningCamera? Opening=null, ElementCurve OpeningCurve=ElementCurve.Swift)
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
                s.Curve?.Valid()==false || s.LeadOffset is not (>=0 and <=1) || s.ReturnOffset is not (>=0 and <=1) ||
                s.Opening is { } opening && !Enum.IsDefined(opening) || !Enum.IsDefined(s.OpeningCurve) ||
                !Enum.IsDefined(s.Entrance) || !Enum.IsDefined(s.Easing))
                throw new InvalidDataException("屏幕 3D 的时间、角度或效果强度无效。");
            previous = s.End;
        }
    }

    private const long Adjacency=750; // 1/120 s in the 90 kHz clock.
    private static int Last(SpatialShot[] shots,long tick)
    {
        int lo=0, hi=shots.Length;
        while(lo<hi)
        {
            int mid=(lo+hi)/2;
            if(shots[mid].Start<=tick)lo=mid+1; else hi=mid;
        }
        return lo-1;
    }
    public static SpatialShot? Active(SpatialShot[]? shots,long tick)
    {
        if(shots==null)return null;
        int i=Last(shots,tick);
        return i>=0 && tick<shots[i].End ? shots[i] : null;
    }

    // DogSC ScreenMotionTrack: a touching successor replaces the return.
    // Even an isolated seek can evaluate the correct pose without older frames.
    internal static SpatialShot? Receiving(SpatialShot[] shots,long edge)
    {
        int i=Last(shots,edge+Adjacency);
        if(i<0 || Math.Abs(shots[i].Start-edge)>Adjacency || i>0 && shots[i].Start-shots[i-1].End<=Adjacency)return null;
        return shots[i];
    }
    internal float Incoming(long tick)
    {
        if(tick<Start)return 0;
        float len=End-Start,tail=ExitMs*90f;
        float lead=SlowPush ? Math.Max(1,len-Math.Min(len-1,tail)):EnterMs*90f;
        lead*=Math.Min(1,len/Math.Max(1,lead+tail));
        return lead==0 ? 1:Ease(LeadOffset+(1-LeadOffset)*(tick-Start)/lead,false);
    }

    public static SpatialFrame? Sample(SpatialShot[]? shots,long tick,float aspect,Vector2 cursor,FollowTrack? follow=null)
    {
        if(shots==null)return null;
        int i=Last(shots,tick);
        if(i<0)return null;
        var shot=shots[i];
        if(shot.Opening!=null && tick>=shot.End)return null;
        bool joins=i+1<shots.Length && shots[i+1].Start-shot.End<=Adjacency;
        var mixed=joins?null:follow?.OutgoingTilt(shot,tick);
        if(tick>=shot.End && !joins && mixed is not >0)return null;
        var from=i>0 && shots[i-1].Opening==null && shot.Start-shots[i-1].End<=Adjacency ? shots[i-1]:null;
        return shot.Resolve(tick,aspect,cursor,from,joins,mixed);
    }

    private float Ease(float x,bool returning)
    {
        x=Math.Clamp(x,0,1);
        if(!returning && SlowPush)return (float)FollowTrack.Bezier(.28,.08,.72,.92,x);
        if(Curve is { } c)return (float)FollowTrack.Bezier(c.X1,c.Y1,c.X2,c.Y2,x);
        return Easing switch
        {
            LensEasing.Linear=>x,
            LensEasing.Quintic=>(float)FollowTrack.Bezier(.82,0,.18,1,x),
            LensEasing.Spring=>Math.Clamp(1-MathF.Exp(-7*x)*(MathF.Cos(8*x)+.875f*MathF.Sin(8*x))*(1-x*x),0,1),
            _=>(float)FollowTrack.Bezier(.65,0,.35,1,x)
        };
    }

    private Vector2 Anchor(Vector2 cursor)
    {
        var pos=new Vector2(X*.01f,Y*.01f);
        return Follow ? Vector2.Clamp(pos+cursor-new Vector2(.5f),Vector2.Zero,Vector2.One) : pos;
    }
    private Vector2 Tilt(Vector2 cursor) => DynamicTilt
        ? new(Math.Clamp(Pitch+(cursor.Y-.5f)*12,-75,75),Math.Clamp(Yaw-(cursor.X-.5f)*16,-75,75))
        : new(Pitch,Yaw);

    public SpatialPlane At(long tick,float aspect,Vector2 cursor) => Resolve(tick,aspect,cursor,null,false).Plane;
    private SpatialFrame Resolve(long tick,float aspect,Vector2 cursor,SpatialShot? from,bool joins,float? mixed=null)
    {
        float len=End-Start, tail=joins?0:ExitMs*90f;
        float lead=SlowPush ? Math.Max(1,len-Math.Min(len-1,tail)):EnterMs*90f;
        float fit=Math.Min(1,len/Math.Max(1,lead+tail));
        float enter=lead==0 ? 1:Ease(LeadOffset+(1-LeadOffset)*(tick-Start)/(lead*fit),false);
        float exit=tail==0 || End-tick>=tail*fit ? 1:
            1-Ease(1-(1-ReturnOffset)*(End-tick)/(tail*fit),true);
        if(mixed.HasValue)exit=mixed.Value;
        float f=from==null ? Math.Min(enter,exit):exit;
        var openingOffset=Vector2.Zero;
        if(Opening is { } mode)
        {
            float t=Math.Clamp((tick-Start)/len,0,1);
            float q=OpeningCurve switch
            {
                ElementCurve.Smooth=>t*t*t*(t*(t*6-15)+10),
                ElementCurve.Gentle=>1-MathF.Pow(1-t,3), _=>1-MathF.Pow(1-t,4)
            };
            q=Math.Clamp(q,0,1);
            float r=1-q,arc=4*q*r;
            f=mode is OpeningCamera.Rise or OpeningCamera.Orbit ? r*(1+1.7f*q):r;
            openingOffset=mode switch
            {
                OpeningCamera.Converge=>new(-1.05f*r,-.62f*r),
                OpeningCamera.SideSlide=>new(-1.12f*r,0),
                OpeningCamera.Light3D=>new(-1.05f*r,.08f*r),
                OpeningCamera.Rise=>new(-.024f*arc,1.18f*r),
                OpeningCamera.Orbit=>new(-1.18f*r,.07f*arc),_=>Vector2.Zero
            };
            from=null;
        }
        float inherit=from==null ? 0:1-enter;
        float Blend(float a,float b)=>a+(b-a)*inherit;
        var mid=new Vector2(.5f);
        cursor=Vector2.Clamp(cursor,Vector2.Zero,Vector2.One);
        var anchor=Anchor(cursor);
        var tilt=Tilt(cursor);
        float roll=Roll, zoom=Scale, perspective=Perspective;
        if(from!=null && inherit>0)
        {
            zoom=Blend(Scale,from.Scale);
            anchor=Vector2.Lerp(anchor,from.Anchor(cursor),inherit*from.Scale/zoom);
            tilt=Vector2.Lerp(tilt,from.Tilt(cursor),inherit);
            roll+=MathF.IEEERemainder(from.Roll-Roll,360)*inherit;
            perspective=Blend(Perspective,from.Perspective);
        }
        float scale=1+(zoom*.01f-1)*f;
        const float rad = MathF.PI/180;
        var (sx,cx) = MathF.SinCos(tilt.X*rad);
        var (sy,cy) = MathF.SinCos(tilt.Y*rad);
        var (sz,cz) = MathF.SinCos(roll*f*rad);
        // Interpolate the two columns before roll so a 180-degree turn
        // never collapses the quad. Corrections use the width/height ratio.
        float mix = Math.Clamp(f*zoom*.01f/scale,0,1);
        float xx=1+(cy-1)*mix, xy=sx*sy*mix, yy=1+(cx-1)*mix;
        var a = new Vector2(xx*cz,(xy*cz-yy*sz)/aspect)*scale;
        var b = new Vector2(xx*sz*aspect,xy*sz+yy*cz)*scale;
        float k = .005f*perspective*mix/MathF.Max(1,aspect);
        var z = new Vector2(-sy*aspect,sx*cy)*k;
        var offset = Entrance switch
        {
            SlideFrom.Bottom => Vector2.UnitY, SlideFrom.Top => -Vector2.UnitY,
            SlideFrom.Left => -Vector2.UnitX, SlideFrom.Right => Vector2.UnitX, _ => Vector2.Zero
        };
        var center=Vector2.Lerp(anchor,mid,f)+openingOffset+offset*(from==null ? 1-enter:0)*1.15f;
        return new(new(a,b,z,center,anchor,f),Blend(Shutter,from?.Shutter??0),
            Blend(Spotlight,from?.Spotlight??0),Blend(Vignette,from?.Vignette??0),Blend(Softness,from?.Softness??0));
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

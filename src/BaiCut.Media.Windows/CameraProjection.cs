using System.Numerics;
using System.Runtime.InteropServices;
using BaiCut.Core;

namespace BaiCut.Media.Windows;

// Same six-sample quadratic flow as DogSC ScreenExposure. All evaluations are
// functions of the source time; seeking backwards never uses a previous pose.
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct CameraProjection(Vector4 Inverse, Vector4 CenterDepth, Vector4 PivotLight,
    Vector4 Flow0, Vector4 Flow1, Vector4 Flow2, Vector4 GradientA, Vector4 GradientB)
{
    public float Enabled => Inverse == default ? 0 : 1;
    public static CameraProjection At(SpatialShot shot, int background, long tick, long local,
        FollowTrack follow, Vector2 focus, float w, float h)
    {
        var current = shot.At(tick,w/h,focus);
        var flow0 = Vector4.Zero; var flow1 = Vector4.Zero; var flow2 = Vector4.Zero;
        static Vector4 Pack(Vector2 u, Vector2 v) => new(u.X,u.Y,v.X,v.Y);
        static Vector4 Color(uint rgb,float w) => new(((rgb>>16)&255)/255f,((rgb>>8)&255)/255f,(rgb&255)/255f,w);
        if (shot.Shutter>0)
        {
            SpatialPlane Sample(int offset)
            {
                var cursor = focus;
                if (shot.Follow || shot.DynamicTilt)
                {
                    var other = follow.At(local+offset);
                    if (other.Visible) cursor = new((float)other.CursorX,(float)other.CursorY);
                }
                return shot.At(tick+offset,w/h,cursor);
            }
            var a = Sample(-750); var b = Sample(750);
            if (a != b)
            {
                Vector2 Flow(float x, float y)
                {
                    var uv = current.Unproject(new Vector2((1+x)*.5f,(1+y)*.5f));
                    return (b.Project(uv)-a.Project(uv))*new Vector2(w,h)*(.005f*shot.Shutter);
                }
                var c=Flow(0,0); var r=Flow(1,0); var l=Flow(-1,0); var d=Flow(0,1); var u=Flow(0,-1);
                flow0=Pack(c,(r-l)*.5f);
                flow1=Pack((d-u)*.5f,(r+l)*.5f-c);
                flow2=Pack((d+u)*.5f-c,Flow(1,1)-r-d+c);
            }
        }
        var swatch=EditorMedia.Swatches[Math.Clamp(background,0,EditorMedia.Swatches.Length-1)];
        float f=current.Weight;
        return new(current.Inverse,Pack(current.Center,current.Depth),
            new(current.Pivot,shot.Spotlight*.01f*f,shot.Vignette*.01f*f),flow0,flow1,flow2,
            Color(swatch.Start,shot.Softness*.01f*f),Color(swatch.End,f));
    }
}

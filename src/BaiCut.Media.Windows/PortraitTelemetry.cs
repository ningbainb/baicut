using System.Diagnostics;
using System.Text.Json;

namespace BaiCut.Media.Windows;

// Diagnostic configuration only. Observe the actual IBasicVideoEffect
// callback of the main player, not timeline timer ticks or paused thumbnails.
public static class PortraitTelemetry
{
    private readonly record struct Row(long Clock,long Stamp,int Width,int Height,double X,double Y,double Zoom);
    private static readonly List<Row> Rows=[];
    private static bool _active;
    public static void Begin(){lock(Rows){Rows.Clear();_active=true;}}
    internal static void Present(long t,int width,int height,double x,double y,double zoom)
    {
        lock(Rows)
        {
            if(!_active||Rows.Count>=40000)return;
            Rows.Add(new(Stopwatch.GetTimestamp(),t,width,height,x,y,zoom));
        }
    }

    public static string End()
    {
        Row[] samples;
        lock(Rows){_active=false;samples=Rows.ToArray();Rows.Clear();}
        if(samples.Length<10)throw new InvalidDataException("No pointer effect delivered by the player.");
        double Ms(long n)=>1000d*n/Stopwatch.Frequency;
        double Round(double n)=>Math.Round(n,2);
        var delta=samples.Zip(samples.Skip(1),(a,b)=>(ms:Ms(b.Clock-a.Clock),dt:b.Stamp-a.Stamp,
            moved:Math.Abs(b.X-a.X)+Math.Abs(b.Y-a.Y)>.00001,zoomed:Math.Abs(a.Zoom-b.Zoom)>.00001)).ToArray();
        var wall=delta.Select(v=>v.ms).Order().ToArray();
        var duration=Ms(samples[^1].Clock-samples[0].Clock);
        int moves=delta.Count(v=>v.moved),zooms=delta.Count(v=>v.zoomed);
        if(duration<=0||moves==0||zooms==0)throw new InvalidDataException("No pointer or zoom motion reached the renderer.");
        return JsonSerializer.Serialize(new{
            frames=samples.Length,size=$"{samples[0].Width}x{samples[0].Height}",wallMs=Round(duration),
            elapsedMediaMs=Round((samples[^1].Stamp-samples[0].Stamp)/90d),fps=Round(1000*delta.Length/duration),
            p95Ms=Round(wall[(int)(wall.Length*.95)]),p99Ms=Round(wall[(int)(wall.Length*.99)]),
            maxMs=Round(wall[^1]),over50=wall.Count(v=>v>50),ptsGaps=delta.Count(v=>v.dt>1510),
            repeated=delta.Count(v=>v.dt<=0),moves,zooms
        });
    }
}

internal sealed partial class PointerEffect
{
    partial void ProbePresented(long tick,Vortice.Direct3D11.ID3D11Texture2D surface)
    {
        if(_camera==null)return;
        var desc=surface.Description;
        var pose=_camera.At(tick-_timelineStart,_spatial?.Shots);
        PortraitTelemetry.Present(tick,(int)desc.Width,(int)desc.Height,pose.CursorX,pose.CursorY,pose.Scale);
    }
}

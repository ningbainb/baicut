using System.Diagnostics;
using System.Text.Json;

namespace BaiCut.Media.Windows;

// Diagnostic configuration only. Observe actual pointer draws on both
// renderers, plus swap chain submission when the player owns the chain.
public static class PortraitTelemetry
{
    private readonly record struct Row(long Clock,long Entry,long Stamp,int Width,int Height,double X,double Y,double Zoom,int Gc,long Pause);
    private static readonly List<(long Qpc,long Media,int Indexing,int Deferrals)> Clocks=[];
    public static void Position(long media,OriginalFrames? index)
    {
        lock(Rows)if(_active&&Clocks.Count<40000)
            Clocks.Add((Stopwatch.GetTimestamp(),media,index?.ScanActive==true?1:0,index?.Deferrals??0));
    }
    private static readonly List<Row> Rows=[];
    private static readonly List<(long Qpc,long Pts)> Submissions=[];
    private static bool _active;
    private static long _allocated,_paused;
    private static int _gen0,_gen2;
    public static void Begin()
    {
        lock(Rows)
        {
            Rows.Clear();Clocks.Clear();Submissions.Clear();
            _allocated=GC.GetTotalAllocatedBytes();_paused=GC.GetTotalPauseDuration().Ticks;
            _gen0=GC.CollectionCount(0);_gen2=GC.CollectionCount(2);
            _active=true;
        }
    }
    internal static void Present(long start,long t,int width,int height,double x,double y,double zoom)
    {
        lock(Rows)
        {
            if(!_active||Rows.Count>=40000)return;
            Rows.Add(new(Stopwatch.GetTimestamp(),start,t,width,height,x,y,zoom,GC.CollectionCount(0),GC.GetTotalPauseDuration().Ticks));
        }
    }

    private static long _last=-1;
    public static long LastSubmission=>Interlocked.Read(ref _last);
    internal static void Submit(long stamp)
    {
        Interlocked.Exchange(ref _last,stamp);
        lock(Rows)if(_active&&Submissions.Count<40000)
            Submissions.Add((Stopwatch.GetTimestamp(),stamp));
    }

    public static string End(string path)
    {
        long allocated=GC.GetTotalAllocatedBytes()-_allocated;
        double pauseMs=(GC.GetTotalPauseDuration().Ticks-_paused)/10000d;
        int g0=GC.CollectionCount(0)-_gen0,g2=GC.CollectionCount(2)-_gen2;
        Row[] samples;
        lock(Rows){_active=false;samples=Rows.ToArray();Rows.Clear();}
        if(samples.Length<10)throw new InvalidDataException("No pointer effect delivered by the player.");
        double Ms(long n)=>1000d*n/Stopwatch.Frequency;
        double Round(double n)=>Math.Round(n,2);
        var delta=samples.Zip(samples.Skip(1),(a,b)=>(ms:Ms(b.Clock-a.Clock),dt:b.Stamp-a.Stamp,
            moved:Math.Abs(b.X-a.X)+Math.Abs(b.Y-a.Y)>.00001,zoomed:Math.Abs(a.Zoom-b.Zoom)>.00001)).ToArray();
        var wall=delta.Select(v=>v.ms).Order().ToArray();
        var duration=Ms(samples[^1].Clock-samples[0].Clock);
        if(Clocks.Count==0)throw new InvalidDataException("No player clock samples");
        // For 1x continuous playback only. Extrapolate from the previous
        // playback-session tick, retaining its age for quality checks.
        var work=new double[delta.Length];
        var lead=new double[delta.Length];
        var idle=new double[delta.Length];
        int j=0,collections=0,indexSlow=0;
        double leastReserve=double.MaxValue;
        using(var output=new StreamWriter(path))
        {
            output.WriteLine("pts90,delta90,wallMs,deliveryWaitMs,effectMs,aheadMs,clockAgeMs,gc,pauseMs,priorReserveMs,indexBusy,deferrals");
            for(int i=0;i<delta.Length;i++)
            {
                var a=samples[i];var b=samples[i+1];
                while(j+1<Clocks.Count&&Clocks[j+1].Qpc<=b.Clock)j++;
                double age=Ms(b.Clock-Clocks[j].Qpc);
                lead[i]=(b.Stamp-Clocks[j].Media)/90d-age;
                work[i]=Ms(b.Clock-b.Entry);
                idle[i]=Ms(b.Entry-a.Clock);
                double prior=lead[i]-delta[i].dt/90d;
                leastReserve=Math.Min(leastReserve,prior);
                if(delta[i].ms>50&&a.Gc!=b.Gc)collections++;
                if(delta[i].ms>50&&Clocks[j].Indexing!=0)indexSlow++;
                output.WriteLine(FormattableString.Invariant($"{b.Stamp},{b.Stamp-a.Stamp},{delta[i].ms:F3},{idle[i]:F3},{work[i]:F3},{lead[i]:F3},{age:F3},{b.Gc-a.Gc},{(b.Pause-a.Pause)/10000d:F3},{prior:F3},{Clocks[j].Indexing},{Clocks[j].Deferrals}"));
            }
        }
        var clockIntervals=Clocks.Zip(Clocks.Skip(1),(a,b)=>Ms(b.Qpc-a.Qpc)).Order().ToArray();
        var slow=Enumerable.Range(0,delta.Length).Where(i=>delta[i].ms>50).ToArray();
        var workOrder=work.Order().ToArray();
        object? swapChain=null;
        if(Submissions.Count>1)
        {
            using var log=new StreamWriter(Path.ChangeExtension(path,"present.csv"));
            log.WriteLine("pts100ns,delta100ns,submitMs");
            var intervals=new double[Submissions.Count-1];
            int gaps=0,repeats=0;
            for(int i=0;i<intervals.Length;i++)
            {
                var a=Submissions[i];var b=Submissions[i+1];
                long dt=b.Pts-a.Pts;
                if(dt>167000)gaps++;
                if(dt<=0)repeats++;
                intervals[i]=Ms(b.Qpc-a.Qpc);
                log.WriteLine(FormattableString.Invariant($"{b.Pts},{dt},{intervals[i]:F3}"));
            }
            Array.Sort(intervals);
            swapChain=new{count=Submissions.Count,gaps,repeats,p95=Round(intervals[(int)(intervals.Length*.95)]),
                p99=Round(intervals[(int)(intervals.Length*.99)]),max=Round(intervals[^1]),over50=intervals.Count(ms=>ms>50)};
        }
        int moves=delta.Count(v=>v.moved),zooms=delta.Count(v=>v.zoomed);
        if(duration<=0||moves==0||zooms==0)throw new InvalidDataException("No pointer or zoom motion reached the renderer.");
        return JsonSerializer.Serialize(new{
            swapChain,leastReserve=Round(leastReserve),indexSlow,deferrals=Clocks[^1].Deferrals-Clocks[0].Deferrals,
            timerP95=clockIntervals.Length==0?0:Round(clockIntervals[(int)(clockIntervals.Length*.95)]),
            burst=wall.Count(v=>v<3),over30=wall.Count(v=>v>30),over45=wall.Count(v=>v>45),
            allocatedMiB=Round(allocated/1048576d),gc=g0,full=g2,pauseMs=Round(pauseMs),
            insideOver50=work.Count(v=>v>50),waitOver50=idle.Count(v=>v>50),
            work95=Round(workOrder[(int)(work.Length*.95)]),workMax=Round(workOrder[^1]),waitMax=Round(idle.Max()),
            lateCount=lead.Count(x=>x<0),minAhead=Round(lead.Min()),medianAhead=Round(lead.Order().ElementAt(lead.Length/2)),
            longWorkMax=Round(slow.Select(i=>work[i]).DefaultIfEmpty().Max()),
            lateSlow=slow.Count(i=>lead[i]<0),longWithGC=collections,clockSamples=Clocks.Count,
            frames=samples.Length,size=$"{samples[0].Width}x{samples[0].Height}",wallMs=Round(duration),
            elapsedMediaMs=Round((samples[^1].Stamp-samples[0].Stamp)/90d),fps=Round(1000*delta.Length/duration),
            p95Ms=Round(wall[(int)(wall.Length*.95)]),p99Ms=Round(wall[(int)(wall.Length*.99)]),
            maxMs=Round(wall[^1]),over50=wall.Count(v=>v>50),ptsGaps=delta.Count(v=>v.dt>1510),
            repeated=delta.Count(v=>v.dt<=0),moves,zooms
        });
    }
}

public sealed partial class PausedVideo
{
    partial void Submitted(long stamp)=>PortraitTelemetry.Submit(stamp);
}

public sealed partial class OriginalFrames
{
    private volatile bool _scanning;
    private int _deferrals;
    internal bool ScanActive=>_scanning;
    internal int Deferrals=>Volatile.Read(ref _deferrals);
    partial void Scanning(bool active)=>_scanning=active;
    partial void DeferredBlock()=>Interlocked.Increment(ref _deferrals);
}

public sealed partial class AngleSurface
{
    public bool[] DiagnosticWorkers()=>_planes.Select(p=>!p.Worker.IsCompleted).ToArray();
}

internal sealed partial class PointerEffect
{
    [ThreadStatic]private static long _entry;
    partial void ProbeEntered()=>_entry=Stopwatch.GetTimestamp();
    partial void ProbePresented(long tick,Vortice.Direct3D11.ID3D11Texture2D surface)
    {
        if(_camera==null)return;
        var desc=surface.Description;
        var pose=_camera.At(tick-_timelineStart,_spatial?.Shots);
        PortraitTelemetry.Present(_entry,tick,(int)desc.Width,(int)desc.Height,pose.CursorX,pose.CursorY,pose.Scale);
    }
}

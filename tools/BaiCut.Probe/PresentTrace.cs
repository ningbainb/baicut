using BaiCut.Core;
using BaiCut.Media.Windows;
using Vortice.DXGI;

namespace BaiCut.Probe;

// Correlate only this synthetic swap chain with WGC. A Present return is not
// proof of scan-out. Keep real timestamps until the offline join; emit offsets only.
internal sealed class PresentTrace(int seconds)
{
    private readonly long[] _done=new long[(seconds+5)*64];
    private readonly int[] _wait=new int[(seconds+5)*64];
    private readonly long[] _paused=new long[(seconds+5)*64];
    private readonly uint[] _shown=new uint[(seconds+5)*64];
    private readonly uint[] _refresh=new uint[(seconds+5)*64];
    private int _used;
    public int Readable { get; private set; }

    public void Presented(long before,IDXGISwapChain chain)
    {
        long now=RecordingSession.Now;
        if (_used>=_done.Length) return;
        _done[_used]=now;
        _wait[_used]=(int)Math.Clamp(now-before,0,int.MaxValue);
        _paused[_used]=GC.GetTotalPauseDuration().Ticks;
        // Read without forcing DwmFlush. Counters may lag, be unsupported
        // or become disjoint on display changes. Publish only valid deltas.
        if (chain.GetFrameStatistics(out var stats).Success && stats.PresentCount>0 && stats.PresentRefreshCount>0)
        {
            _shown[_used]=stats.PresentCount;
            _refresh[_used]=stats.PresentRefreshCount;
            ++Readable;
        }
        ++_used;
    }

    private int LowerBound(long ticks)
    {
        int i=Array.BinarySearch(_done,0,_used,ticks);
        return i>=0 ? i : ~i;
    }
    public object Match(FrameGap span)
    {
        static double Ms(long ticks)=>Math.Round(ticks/10000d,3);
        long start=span.SourceTicks-span.Interval;
        int from=LowerBound(start),to=LowerBound(span.SourceTicks);
        long stall=0,wait=0;
        for(int i=Math.Max(1,from);i<=Math.Min(to,_used-1);i++)
        {
            stall=Math.Max(stall,_done[i]-_done[i-1]);
            wait=Math.Max(wait,_wait[i]);
        }
        long gc=to<1 || from>=_used ? 0 : _paused[Math.Min(to,_used-1)]-_paused[Math.Max(0,from-1)];
        int first=Math.Max(0,from-1),last=Math.Min(_used-1,to-1);
        uint? Delta(uint[] samples) => last>first && samples[first]!=0 && samples[last]>=samples[first] &&
            samples[last]-samples[first]<=1024 ? samples[last]-samples[first] : null;
        return new
        {
            endSeconds=Math.Round(span.EndPts/1e7,4),sourceMs=Ms(span.Interval),
            arrivalMs=Ms(span.Arrival),priorDelayMs=Ms(span.PrecedingDelay),delayMs=Ms(span.Delay),
            lockMs=Ms(span.LockWait),span.QueueDepth,span.EmptyProbes,lastEmptyMs=Ms(span.LastEmpty),
            presents=to-from,presentCountDelta=Delta(_shown),refreshDelta=Delta(_refresh),
            maxPresentIntervalMs=Ms(stall),maxPresentWaitMs=Ms(wait),gcPauseMs=Ms(gc)
        };
    }
}

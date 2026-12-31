namespace BaiCut.Core;

// The recording clock excludes pauses. WGC's raw source time and the arrival
// clock share the QPC epoch, so their difference measures delivery delay.
public readonly record struct FrameGap(long EndPts, long SourceTicks, long Interval, long Arrival,
    long Delay, long PrecedingDelay, long LockWait, int QueueDepth)
{
    public double GapMs => Interval / (double)TimeSpan.TicksPerMillisecond;
    public double DelayMs => Delay / (double)TimeSpan.TicksPerMillisecond;
    public double PrecedingDelayMs => PrecedingDelay / (double)TimeSpan.TicksPerMillisecond;
    public double LockWaitMs => LockWait / (double)TimeSpan.TicksPerMillisecond;
}

/// One writer, inspect the snapshot only after capture. No per-frame allocation.
/// Keep the worst intervals even when the source is idle for hours.
public sealed class FrameGapLog
{
    private readonly FrameGap[] _events;
    private long _pts=-1, _arrival, _one=long.MinValue, _two=long.MinValue, _three=long.MinValue, _max;
    private int _used, _shortest;

    public FrameGapLog(int capacity) => _events=new FrameGap[Math.Clamp(capacity,1,2048)];
    public int Count {get;private set;}
    public long Longest => Interlocked.Read(ref _max);

    public void Add(long pts,long source,long arrival,long wait,int depth)
    {
        if (pts<=_pts) return;
        long delay=arrival-source;
        long gap=pts-_pts;
        if (_pts>=0 && gap>_max) Interlocked.Exchange(ref _max,gap);
        if (_pts>=0 && gap>TimeSpan.TicksPerSecond/20)
        {
            Count++;
            if (_used<_events.Length || gap>_events[_shortest].Interval)
            {
                int i=_used<_events.Length ? _used++ : _shortest;
                _events[i]=new(pts,source,gap,arrival-_arrival,delay,
                    Math.Max(_one,Math.Max(_two,_three)),wait,depth);
                if (_used==_events.Length)
                {
                    _shortest=0;
                    for (int j=1;j<_used;j++)
                        if (_events[j].Interval<_events[_shortest].Interval) _shortest=j;
                }
            }
        }
        (_pts,_arrival,_one,_two,_three)=(pts,arrival,delay,_one,_two);
    }

    public FrameGap[] Snapshot() => _events.AsSpan(0,_used).ToArray().OrderByDescending(x=>x.Interval).ToArray();
}

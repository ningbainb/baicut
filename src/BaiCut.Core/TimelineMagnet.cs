namespace BaiCut.Core;

// Port of DogSC 0.4.5 EditorTimelineMagneticSnap.swift (MIT, third_party/dogsc).
// Immutable target set per gesture, 90 kHz ticks throughout. Only distances
// and hysteresis use the visible scale. Never round a cut to a display frame.
public sealed class TimelineMagnet
{
    private readonly long[] _points;
    private readonly long? _initial;
    private readonly long _tail;
    private long? _suppressStart, _suppressEnd;
    private long _heldOffset;
    public long? Target {get;private set;}

    // Only the sorted coordinates can be shared by scrubs. Suppressed
    // endpoints and hysteresis belong to the new gesture, never the index.
    public sealed class Index
    {
        internal readonly long[] Points;
        public Index(IEnumerable<long> targets)
        {
            var sorted=targets.ToArray();
            Array.Sort(sorted);
            int end=0;
            for(int i=0;i<sorted.Length;i++)
                if(end==0 || sorted[i]!=sorted[end-1])sorted[end++]=sorted[i];
            if(end!=sorted.Length)Array.Resize(ref sorted,end);
            Points=sorted;
        }
        public TimelineMagnet Begin(long? initial=null,long length=0)=>new(this,initial,length);
    }

    public TimelineMagnet(IEnumerable<long> targets,long? initial,long length=0)
        :this(new Index(targets),initial,length) { }

    private TimelineMagnet(Index index,long? initial,long length)
    {
        _points=index.Points;
        _initial=initial;
        _tail=Math.Max(0,length);
        if (initial is not {} origin)return;
        if (Array.BinarySearch(_points,origin)>=0) _suppressStart=origin;
        if (_tail>0 && Array.BinarySearch(_points,origin+_tail)>=0) _suppressEnd=origin+_tail;
    }

    public long Resolve(long proposed,double ticksPerPixel,long min,long max,bool bypass=false)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(min,max);
        long raw=Math.Clamp(proposed,min,max);
        if (!(ticksPerPixel>0) || !double.IsFinite(ticksPerPixel))
        { Target=null; return raw; }
        double capture=7*ticksPerPixel, escape=14*ticksPerPixel;
        bool Away(long p)=>Math.Abs(proposed-p)>escape && Math.Abs(proposed+_tail-p)>escape;
        if (_suppressStart is {} first && Away(first)) _suppressStart=null;
        if (_suppressEnd is {} last && Away(last)) _suppressEnd=null;
        if (bypass) { Target=null;return raw; }

        long best=long.MaxValue,anchor=0,offset=0;
        void Edge(long bias)
        {
            long position=proposed+bias;
            int middle=Array.BinarySearch(_points,position);
            if (middle<0) middle=~middle;
            for (int step=-1;step<=1;step+=2)
            {
                for (int i=step<0?middle-1:middle;(uint)i<(uint)_points.Length;i+=step)
                {
                    long p=_points[i];
                    long distance=Math.Abs(p-position);
                    if(distance>capture || distance>=best)break;
                    if (p==_suppressStart || p==_suppressEnd || p-bias<min || p-bias>max)continue;
                    if (_initial is {} start)
                    {
                        long from=p-start-bias;
                        if(from!=0 && Math.Abs(from)<=capture && Math.Sign(from)!=Math.Sign(proposed-start))continue;
                    }
                    (best,anchor,offset)=(distance,p,bias);
                    break;
                }
            }
        }
        Edge(0);
        if(_tail>0)Edge(_tail);
        if (Target is {} prior && prior-_heldOffset>=min && prior-_heldOffset<=max)
        {
            long held=Math.Abs(proposed+_heldOffset-prior);
            if(held<=escape && !(best<held && (best<.5*ticksPerPixel || best+2*ticksPerPixel<held)))
                return prior-_heldOffset;
        }
        if(best==long.MaxValue){Target=null;return raw;}
        Target=anchor;
        _heldOffset=offset;
        return anchor-offset;
    }
}

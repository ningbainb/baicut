namespace BaiCut.Core;

// Convert cut boundaries once, not each frame's duration. Programme time
// increases even where a cut jumps backward or repeats source material.
public sealed class PlaybackRuns
{
    public readonly record struct Point(int Run,long Programme,long Source,long Limit)
    {
        public long Until(long frameEnd)=>Math.Min(Limit,Programme+(frameEnd-Source));
    }

    private readonly long[] _from,_source;
    public long End {get;}

    public PlaybackRuns(long duration,IReadOnlyList<(long From,long Source)> spans)
    {
        if(spans.Count<1||spans[0].From!=0)throw new ArgumentException("Missing first cut.");
        End=EditSession.Time(duration).Ticks;
        _from=new long[spans.Count];
        _source=new long[spans.Count];
        for(int i=0;i<spans.Count;i++)
        {
            var (from,source)=spans[i];
            if(source<0||from>=duration||i>0&&from<=spans[i-1].From)throw new ArgumentException("Invalid cut sequence.");
            _from[i]=EditSession.Time(from).Ticks;
            _source[i]=EditSession.Time(source).Ticks;
        }
    }

    public Point At(long programme)
    {
        if(programme<0||programme>=End)throw new ArgumentOutOfRangeException(nameof(programme));
        int i=Array.BinarySearch(_from,programme);
        if(i<0)i=~i-1;
        return new(i,programme,checked(_source[i]+(programme-_from[i])),i+1<_from.Length?_from[i+1]:End);
    }
}

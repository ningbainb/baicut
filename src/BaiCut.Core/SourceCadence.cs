namespace BaiCut.Core;

// Source cadence, not encoder throughput. An idle window may legitimately
// publish no frames. Only arm the deadline after sustained movement.
public sealed class SourceCadence(int fps)
{
    private readonly long _period=TimeSpan.TicksPerSecond/Math.Clamp(fps,1,240);
    private int _regular, _misses;
    public int Misses=>Volatile.Read(ref _misses);

    public void Sample(long interval)
    {
        if (interval<=0 || interval>_period*18) _regular=0;
        else if (interval*4<=_period*5) _regular=Math.Min(8,_regular+1);
        else if (_regular>=4 && interval*4>=_period*7)
        {
            Interlocked.Increment(ref _misses);
            _regular-=2;
        }
    }

    public bool Poll(long silence) => _regular>=4 && silence*4>=_period*5 && silence<_period*10;

    // Extra WGC surfaces are BGRA at input size, even for downscaled output.
    // Spend at most two 1080p surfaces on this burst margin. Keep UHD bounded.
    public static int SurfaceCount(int width,int height,int fps,bool hevc) =>
        !hevc || fps!=60 ? 3 : ((long)width*height) switch
        {
            <=1920*1080 => 5,
            <=2560*1440 => 4,
            _ => 3
        };
}

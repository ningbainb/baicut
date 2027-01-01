namespace BaiCut.Core;

// Source cadence, not encoder throughput. An idle window may legitimately
// publish no frames. Only arm the deadline after sustained movement.
public sealed class SourceCadence(int fps)
{
    private readonly long _period=TimeSpan.TicksPerSecond/Math.Clamp(fps,1,240);
    private int _regular, _misses, _warnings;
    private bool _warned;
    public int Misses=>Volatile.Read(ref _misses);

    public int Warnings=>Volatile.Read(ref _warnings);
    // Probe and sample share the capture gate. A late callback must not
    // extend a warning that is already active for the very same interval.
    public void LateProbe()
    {
        if (_warned) return;
        _warned=true;
        Interlocked.Increment(ref _warnings);
    }

    public void Sample(long interval)
    {
        if (interval<=0 || interval>_period*18) _regular=0;
        else if (interval*4<=_period*5) _regular=Math.Min(8,_regular+1);
        else if (_regular>=4 && interval*10>=_period*14)
        {
            // At 120 Hz one slipped refresh produces a 25 ms interval on
            // a moving 60 fps window. Back off before it grows to 33/50 ms.
            bool missed=interval*4>=_period*7;
            if (missed) Interlocked.Increment(ref _misses);
            if (!_warned) Interlocked.Increment(ref _warnings);
            _regular-=missed?2:1;
        }
        _warned=false;
    }

    public bool Poll(long silence) => _regular>=4 && silence*4>=_period*5 && silence<_period*10;

    // Arm relative to arrival, not the end of a potentially slow codec call.
    // One early check, then half-period checks for a short burst only.
    public int WaitMilliseconds(long silence)
    {
        if (silence<0 || Volatile.Read(ref _regular)<4 || silence>=_period*4) return 32;
        long first=(_period*5+3)/4;
        long wait=silence<first ? first-silence : _period/2;
        return (int)Math.Clamp((wait+9999)/10000,1,32);
    }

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

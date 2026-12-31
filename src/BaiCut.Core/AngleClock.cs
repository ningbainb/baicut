namespace BaiCut.Core;

// The media player's 90 kHz playhead is authoritative. Interpolate between UI
// ticks; stop on duplicate positions (buffering) and rebase on actual jumps.
public sealed class AngleClock
{
    private long _last=-1,_base;
    private double _time,_rate,_advanced;
    private bool _running;
    public double Rate=>_rate;

    public long At(double seconds)=>
        _base+(long)Math.Round(Math.Clamp(seconds-_time,0,.100)*90_000*_rate);

    // Source intervals and lateness are in 100 ns units. Return a
    // relative 90 kHz delay. A late first frame should not cause a pair
    // of consecutive presents within one display refresh. Avoid any
    // delay for a real catch-up, pause or non-contiguous source change.
    public static long Spacing(long interval,long late,double elapsed,double speed)
    {
        if(speed<=0 || interval<=0 || interval>1_000_000 || late>=interval)return 0;
        double remaining=interval*.8/10_000_000-elapsed*speed;
        return remaining>0?(long)Math.Ceiling(90_000*remaining):0;
    }

    public bool Sync(long tick,double seconds,bool running,double speed)
    {
        long delta=tick-At(seconds);
        bool jump=_last<0 || tick<_last || Math.Abs(delta)>9000;
        // The player can report the same timestamp on two consecutive
        // UI ticks, then catch up. Keep a single display interval running,
        // but stop extrapolating on a real stall, a pause or a rate change.
        if(!jump && running && _running && tick==_last && _rate==speed &&
            seconds-_advanced<.041/Math.Max(1,speed))return false;
        if(tick!=_last || running!=_running || jump)_advanced=seconds;
        double rate=running && (!_running || _last!=tick)?speed:0;
        _running=running;
        _base=tick;
        // Smooth timer noise but never ease between discontinuous timestamps.
        if(!jump && rate>0 && _rate==rate && Math.Abs(delta)<5400)
            _base+=Math.Clamp(delta/5,-180,180)-delta;
        _time=seconds;
        _rate=rate;
        _last=tick;
        return jump;
    }
}

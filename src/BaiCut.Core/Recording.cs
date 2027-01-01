namespace BaiCut.Core;

public readonly record struct FrameRect(int X, int Y, int Width, int Height);
public readonly record struct CaptureSize(int Width, int Height)
{
    public static CaptureSize FromSource(int width, int height, int limit)
    {
        if (limit is not (0 or 720 or 1080 or 1440 or 2160))
            throw new ArgumentOutOfRangeException(nameof(limit));
        int shorter = limit == 0 ? 2160 : limit;
        int longer = shorter * 16 / 9;
        var bounds = width >= height ? new CaptureSize(longer, shorter) : new CaptureSize(shorter, longer);
        var rect = bounds.Fit(width, height, false);
        return new CaptureSize(rect.Width, rect.Height);
    }

    public FrameRect Fit(int width, int height, bool upscale = true)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 2);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 2);
        // NV12 chroma samples cover 2x2 pixels. Keep all edges aligned to the chroma grid.
        int w, h;
        if (!upscale && width <= Width && height <= Height) (w, h) = (width, height);
        else if ((long)width * Height >= (long)height * Width)
            (w, h) = (Width, (int)((long)height * Width / width));
        else
            (w, h) = ((int)((long)width * Height / height), Height);
        w = Math.Max(2, w & ~1);
        h = Math.Max(2, h & ~1);
        return new FrameRect((Width - w) / 2 & ~1, (Height - h) / 2 & ~1, w, h);
    }
}

/// <summary>Map monotonic 100 ns device times to the edited recording. Pause intervals are removed.</summary>
public sealed class CaptureClock
{
    private enum State { Ready, Live, Paused, Done }
    private State _state;
    private long _base, _accumulated, _audioStart;
    private bool _muted;
    private readonly Lock _gate = new();

    public bool Start(long now)
    {
        lock (_gate)
        {
            if (_state != State.Ready) return false;
            _state = State.Live;
            _base = now;
            return true;
        }
    }

    public bool Pause(long now)
    {
        lock (_gate)
        {
            if (_state != State.Live) return false;
            _accumulated = At(now);
            _state = State.Paused;
            return true;
        }
    }

    public bool Resume(long now)
    {
        lock (_gate)
        {
            if (_state != State.Paused) return false;
            _base = now;
            _state = State.Live;
            return true;
        }
    }

    public bool Stop(long now)
    {
        lock (_gate)
        {
            if (_state == State.Done) return false;
            _accumulated = At(now);
            _state = State.Done;
            return true;
        }
    }

    private long At(long now) => _accumulated + (_state == State.Live ? Math.Max(0, now - _base) : 0);
    public long Elapsed(long now) { lock (_gate) return At(now); }

    public void SetMuted(bool muted, long now)
    {
        lock (_gate)
        {
            if (_muted == muted) return;
            _muted = muted;
            if (!muted) _audioStart = now;
        }
    }

    // Callback buffers can span a pause or a mute edge. Clip the leading part to the
    // beginning of the current audible segment before placing anything on the mix line.
    public bool TryMapAudio(long end, int frames, int rate, out long first, out int trim)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(frames);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(rate);
        lock (_gate)
        {
            long edge = Math.Max(_base, _audioStart);
            first = 0;
            trim = frames;
            if (_muted || _state != State.Live || end <= edge) return false;
            long boundary = (At(edge) * rate + TimeSpan.TicksPerSecond - 1) / TimeSpan.TicksPerSecond;
            long start = At(end) * rate / TimeSpan.TicksPerSecond - frames;
            trim = (int)Math.Clamp(boundary - start, 0L, frames);
            first = start + trim;
            return trim < frames;
        }
    }

    public bool Map(long timestamp, out long pts)
    {
        lock (_gate)
        {
            pts = At(timestamp);
            return _state == State.Live && timestamp >= _base;
        }
    }
}

/// <summary>Admit one real frame per output slot. A small early tolerance absorbs refresh jitter.</summary>
public sealed class FramePacer
{
    private readonly int _fps;
    private long _lastAccepted = -1, _phase;
    public FramePacer(int fps) => _fps = fps is 30 or 60 ? fps : throw new ArgumentOutOfRangeException(nameof(fps));

    public bool Accept(long ticks)
    {
        // Measure actual source cadence. A late image may recover phase at the next
        // boundary, but a static gap cannot bank an unlimited burst of frames.
        const long period = TimeSpan.TicksPerSecond;
        if (ticks < 0 || ticks <= _lastAccepted) return false;
        if (_lastAccepted < 0 || ticks - _lastAccepted >= 2 * period / _fps)
            _phase = 0;
        else
        {
            long elapsed = (ticks - _lastAccepted) * _fps;
            long phase = _phase + elapsed - period;
            if (elapsed < period * 38 / 100 || phase < -period * 24 / 100) return false;
            _phase = Math.Min(period * 72 / 100,phase);
        }
        _lastAccepted = ticks;
        return true;
    }
}

public enum RecorderPhase { Idle, Picking, Countdown, Starting, Live, Paused, Saving, Review }

/// <summary>Owned by the UI dispatcher. Ignore duplicate clicks and late notifications.</summary>
public sealed class RecorderFlow
{
    public RecorderPhase Phase { get; private set; }
    private bool Enter(bool valid, RecorderPhase next)
    {
        if (valid) Phase = next;
        return valid;
    }
    public long Generation {get;private set;}
    public bool Begin()
    {
        if(!Enter(Phase is RecorderPhase.Idle or RecorderPhase.Review,RecorderPhase.Picking))return false;
        Generation++;
        return true;
    }
    public bool Finish(long generation,TakeEnd action)=>generation==Generation &&
        (action==TakeEnd.Save || action is TakeEnd.Restart or TakeEnd.Discard && Phase is RecorderPhase.Live or RecorderPhase.Paused)
        && Stop();
    public bool Arm() => Enter(Phase == RecorderPhase.Picking, RecorderPhase.Countdown);
    public bool Start() => Enter(Phase == RecorderPhase.Countdown, RecorderPhase.Starting);
    public bool Live() => Enter(Phase == RecorderPhase.Starting, RecorderPhase.Live);
    public bool TogglePause() => Phase == RecorderPhase.Live
        ? Enter(true, RecorderPhase.Paused) : Enter(Phase == RecorderPhase.Paused, RecorderPhase.Live);
    public bool Stop() => Enter(Phase is RecorderPhase.Starting or RecorderPhase.Live or RecorderPhase.Paused, RecorderPhase.Saving);
    public bool Cancel() => Enter(Phase is RecorderPhase.Picking or RecorderPhase.Countdown, RecorderPhase.Idle);
    public void Complete() => Phase = RecorderPhase.Review;
    public void Reset() => Phase = RecorderPhase.Idle;
}

namespace BaiCut.Core;

/// <summary>Bounded stereo PCM indexed by absolute sample number, with silence in missing regions.</summary>
public sealed class AudioRing
{
    private readonly short[] _samples;
    private readonly long[] _frames;
    private readonly Lock _gate = new();

    public AudioRing(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        _samples = new short[checked(capacity * 2)];
        _frames = new long[capacity];
        Array.Fill(_frames, -1L);
    }

    public void Write(long first, ReadOnlySpan<short> samples)
    {
        if (samples.Length % 2 != 0) throw new ArgumentException("Incomplete stereo sample.", nameof(samples));
        lock (_gate)
        {
            for (int i = 0; i < samples.Length; i += 2, first++)
            {
                if (first < 0) continue;
                int slot = (int)(first % _frames.Length);
                _samples[2 * slot] = samples[i];
                _samples[2 * slot + 1] = samples[i + 1];
                _frames[slot] = first;
            }
        }
    }

    public short Read(long frame, int channel)
    {
        if (channel is not (0 or 1)) throw new ArgumentOutOfRangeException(nameof(channel));
        if (frame < 0) return 0;
        lock (_gate)
        {
            int slot = (int)(frame % _frames.Length);
            return _frames[slot] == frame ? _samples[slot * 2 + channel] : (short)0;
        }
    }

    public static void Mix(AudioRing? microphone, AudioRing? system, long first, Span<short> output)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(first);
        if (output.Length % 2 != 0) throw new ArgumentException("Incomplete stereo output.", nameof(output));
        output.Clear();
        microphone?.Add(first, output);
        system?.Add(first, output);
    }

    private void Add(long first, Span<short> output)
    {
        lock (_gate)
        {
            for (int i = 0; i < output.Length; i += 2, first++)
            {
                int slot = (int)(first % _frames.Length);
                if (_frames[slot] != first) continue;
                output[i] = (short)Math.Clamp(output[i] + _samples[slot * 2], short.MinValue, short.MaxValue);
                output[i + 1] = (short)Math.Clamp(output[i + 1] + _samples[slot * 2 + 1], short.MinValue, short.MaxValue);
            }
        }
    }
}

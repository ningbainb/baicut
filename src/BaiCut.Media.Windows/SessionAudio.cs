using System.Runtime.InteropServices;
using BaiCut.Core;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using Vortice.MediaFoundation;
using static Vortice.MediaFoundation.MediaFactory;
using Keys = Vortice.MediaFoundation.MediaTypeAttributeKeys;

namespace BaiCut.Media.Windows;

/// <summary>Align default shared-mode endpoints to the video clock. Missing or idle endpoints insert silence.</summary>
internal sealed class SessionAudio : IDisposable
{
    private const int Hz = 48_000;
    private const int Block = 1024;
    private readonly short[] _samples = new short[2 * Block];
    private readonly CaptureClock _clock;
    private readonly Action<string> _warn;
    private readonly List<WasapiCapture> _devices = [];
    private readonly AudioRing? _microphone, _system;
    private readonly Action<long, short[]>? _testSignal;
    private long _cursor;
    private volatile bool _disposing;

    internal SessionAudio(CaptureClock clock, RecordingOptions options, Action<string> warn)
    {
        _clock = clock;
        _warn = warn;
        _testSignal = options.TestSignal;
        if (_testSignal is not null) return;
        if (options.Microphone) _microphone = StartInput(false);
        if (options.SystemAudio) _system = StartInput(true);
    }

    internal bool Enabled => _testSignal != null || _microphone != null || _system != null;

    private AudioRing? StartInput(bool loopback)
    {
        string title = loopback ? "系统声音" : "麦克风";
        WasapiCapture? tap = null;
        try
        {
            tap = loopback ? new WasapiLoopbackCapture() : new WasapiCapture();
            tap.WaveFormat = new WaveFormat(Hz, 16, 2);
            var ring = new AudioRing(Hz * 3);
            long? next = null;
            tap.DataAvailable += (_, data) =>
            {
                int frames = data.BytesRecorded / 4;
                if (!_clock.TryMapAudio(RecordingSession.Now, frames, Hz, out var start, out var trim))
                {
                    next = null;
                    return;
                }
                // Smooth ordinary device jitter only inside one audible segment.
                if (trim == 0 && next is { } expected && Math.Abs(start - expected) < Hz / 50) start = expected;
                frames -= trim;
                ring.Write(start, MemoryMarshal.Cast<byte, short>(data.Buffer.AsSpan(trim * 4, frames * 4)));
                next = start + frames;
            };
            tap.RecordingStopped += (_, data) =>
            {
                if (!_disposing && data.Exception is not null) _warn($"{title}已断开，视频仍在录制");
            };
            tap.StartRecording();
            _devices.Add(tap);
            return ring;
        }
        catch (Exception)
        {
            tap?.Dispose();
            _warn($"无法使用{title}，请检查设备和系统权限");
            return null;
        }
    }

    internal static int AddStream(IMFSinkWriter writer)
    {
        using var output = MFCreateMediaType();
        using var input = MFCreateMediaType();
        foreach (var type in new[] { output, input })
        {
            type.Set(Keys.MajorType, MediaTypeGuids.Audio).CheckError();
            type.Set(Keys.AudioNumChannels, 2U).CheckError();
            type.Set(Keys.AudioSamplesPerSecond, (uint)Hz).CheckError();
            type.Set(Keys.AudioBitsPerSample, 16U).CheckError();
        }
        output.Set(Keys.Subtype, AudioFormatGuids.Aac).CheckError();
        output.Set(Keys.AudioAvgBytesPerSecond, 20_000U).CheckError();
        output.Set(Keys.AacPayloadType, 0U).CheckError();
        input.Set(Keys.Subtype, AudioFormatGuids.Pcm).CheckError();
        input.Set(Keys.AudioBlockAlignment, 4U).CheckError();
        input.Set(Keys.AudioAvgBytesPerSecond, 4U * Hz).CheckError();
        input.Set(Keys.AllSamplesIndependent, true).CheckError();
        int stream = writer.AddStream(output);
        writer.SetInputMediaType(stream, input, null);
        return stream;
    }

    internal void WriteThrough(long endTicks, bool final, Action<IMFSample>? send)
    {
        if (send is null) return;
        long end = endTicks * Hz / TimeSpan.TicksPerSecond - (final ? 0 : Hz / 8);
        while (end - _cursor >= (final ? 1 : Block))
        {
            int frames = (int)Math.Min(Block, end - _cursor);
            var slice = _samples.AsSpan(0, 2 * frames);
            if (_testSignal is not null) _testSignal(_cursor, _samples);
            else AudioRing.Mix(_microphone, _system, _cursor, slice);
            using var buffer = MFCreateMemoryBuffer(frames * 4);
            buffer.Lock(out var address, out _, out _);
            try { Marshal.Copy(_samples, 0, address, frames * 2); }
            finally { buffer.Unlock(); }
            buffer.CurrentLength = frames * 4;
            using var sample = MFCreateSample();
            sample.AddBuffer(buffer);
            sample.SampleTime = _cursor * TimeSpan.TicksPerSecond / Hz;
            _cursor += frames;
            sample.SampleDuration = _cursor * TimeSpan.TicksPerSecond / Hz - sample.SampleTime;
            send(sample);
        }
    }

    public void Dispose()
    {
        _disposing = true;
        foreach (var device in _devices)
        {
            try { device.StopRecording(); }
            catch (Exception) { /* A disconnected endpoint is already stopped. */ }
            device.Dispose();
        }
    }
}

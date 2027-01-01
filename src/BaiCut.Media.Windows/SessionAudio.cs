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
    private AudioStems? _stems;
    private readonly bool _keepStems;
    private readonly Action<long, short[]>? _systemTest;
    private readonly short[] _testBuffer = new short[2 * Block];
    private long _cursor;
    private volatile bool _disposing;
    private ApplicationAudio? _application;
    private MMDevice? _selected;
    private sealed class SpeechTap(Func<int> epoch)
    {
        internal readonly SpeechWindow Samples=new();
        internal void Feed(ReadOnlySpan<short> input)=>Samples.PushStereo48(input,epoch());
    }
    private SpeechTap? _tap;

    internal async Task Follow(bool chinese,Func<int> epoch,Action<string> heard,CancellationToken token)
    {
        if(_microphone==null)throw new InvalidOperationException("未接入录制麦克风。");
        var tap=new SpeechTap(epoch);
        async IAsyncEnumerable<float[]> Samples([System.Runtime.CompilerServices.EnumeratorCancellation]CancellationToken cancel=default)
        {
            var buffer=new float[SpeechWindow.Capacity];
            while(!_disposing)
            {
                await Task.Delay(500,cancel).ConfigureAwait(false);
                int current=epoch();
                if(current>=0 && tap.Samples.Take(buffer,current) && current==epoch())yield return buffer;
            }
        }
        Interlocked.Exchange(ref _tap,tap);
        try{await SpeechReader.FollowPrompt(Samples(),chinese,heard,token,epoch).ConfigureAwait(false);}
        finally{Interlocked.CompareExchange(ref _tap,null,tap);}
    }

    private float _peak;
    private long _sampleAt;
    internal float Peak=>Environment.TickCount64-Interlocked.Read(ref _sampleAt)<300?Volatile.Read(ref _peak):0;

    internal SessionAudio(CaptureClock clock, RecordingOptions options, Action<string> warn,uint process)
    {
        _clock = clock;
        _warn = warn;
        _testSignal = options.TestSignal;
        _systemTest = options.TestSystem;
        _keepStems = options.KeepStems;
        if (_testSignal is not null) return;
        if(options.Microphone)_microphone=StartInput(false,options.MicrophoneId);
        if(options.SystemAudio)_system=options.SelectedApplicationOnly?StartApplication(process):StartInput(true);
    }

    internal bool Enabled => _testSignal != null || _microphone != null || _system != null;

    private AudioRing? StartApplication(uint process)
    {
        try
        {
            var ring=new AudioRing(Hz*3);
            long? next=null;
            _application=new ApplicationAudio(process,(pcm,frames)=>
            {
                if(!_clock.TryMapAudio(RecordingSession.Now,frames,Hz,out long start,out int trim))
                {next=null;return;}
                if(trim==0 && next is { } expected && Math.Abs(start-expected)<Hz/50)start=expected;
                frames-=trim;
                ring.Write(start,pcm.AsSpan(trim*2,frames*2));
                next=start+frames;
            },_=>_warn("所选应用的声音已中断，未切换到系统混音。"));
            return ring;
        }
        catch(Exception)
        {
            _warn("不能录制所选应用的声音，未切换到系统混音。");
            return null;
        }
    }

    private AudioRing? StartInput(bool loopback,string? input=null)
    {
        string title = loopback ? "系统声音" : "麦克风";
        WasapiCapture? tap = null;
        try
        {
            if(!loopback && !string.IsNullOrEmpty(input))
            {
                using var devices=new MMDeviceEnumerator();
                _selected=PrompterAudio.Find(devices,input)??throw new NotSupportedException();
                tap=new WasapiCapture(_selected);
            }
            else tap = loopback ? new WasapiLoopbackCapture() : new WasapiCapture();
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
                var pcm=MemoryMarshal.Cast<byte,short>(data.Buffer.AsSpan(trim*4,frames*4));
                if(!loopback)
                {
                    Volatile.Read(ref _tap)?.Feed(pcm);
                    int peak=0;
                    for(int i=0;i<pcm.Length;i+=4)peak=Math.Max(peak,Math.Abs((int)pcm[i]));
                    Volatile.Write(ref _peak,Math.Max(peak/32768f,_peak*.94f));
                    Interlocked.Exchange(ref _sampleAt,Environment.TickCount64);
                }
                ring.Write(start,pcm);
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

    internal static int AddStream(IMFSinkWriter writer,bool export=false)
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
        output.Set(Keys.AudioAvgBytesPerSecond, export ? 24_000u : 20_000U).CheckError();
        output.Set(Keys.AacPayloadType, 0U).CheckError();
        input.Set(Keys.Subtype, AudioFormatGuids.Pcm).CheckError();
        input.Set(Keys.AudioBlockAlignment, 4U).CheckError();
        input.Set(Keys.AudioAvgBytesPerSecond, 4U * Hz).CheckError();
        input.Set(Keys.AllSamplesIndependent, true).CheckError();
        int stream = writer.AddStream(output);
        writer.SetInputMediaType(stream, input, null);
        return stream;
    }

    internal AudioStems? OpenStems(string partial)
    {
        if (!_keepStems || ((_microphone == null || _system == null) && (_testSignal == null || _systemTest == null))) return null;
        return _stems = new AudioStems(partial, _warn);
    }

    internal static IMFSample MakeSample(short[] data, int frames, long cursor)
    {
        using var buffer = MFCreateMemoryBuffer(frames * 4);
        buffer.Lock(out var address, out _, out _);
        try { Marshal.Copy(data, 0, address, frames * 2); }
        finally { buffer.Unlock(); }
        buffer.CurrentLength = frames * 4;
        var sample = MFCreateSample();
        sample.AddBuffer(buffer);
        sample.SampleTime = cursor * TimeSpan.TicksPerSecond / Hz;
        sample.SampleDuration = (cursor + frames) * TimeSpan.TicksPerSecond / Hz - sample.SampleTime;
        return sample;
    }

    internal void CommitStems(string path) => _stems?.Commit(path);

    internal void WriteThrough(long endTicks, bool final, Action<IMFSample>? send)
    {
        if (send is null) return;
        long end = endTicks * Hz / TimeSpan.TicksPerSecond - (final ? 0 : Hz / 8);
        while (end - _cursor >= (final ? 1 : Block))
        {
            int frames = (int)Math.Min(Block, end - _cursor);
            var slice = _samples.AsSpan(0, 2 * frames);
            _stems?.Write(_cursor, frames, _microphone, _system, _testSignal, _systemTest);
            if (_testSignal is not null)
            {
                _testSignal(_cursor, _samples);
                if (_systemTest != null)
                {
                    _systemTest(_cursor, _testBuffer);
                    for (int i = 0; i < slice.Length; i++)
                        slice[i] = (short)Math.Clamp(slice[i] + _testBuffer[i], short.MinValue, short.MaxValue);
                }
            }
            else AudioRing.Mix(_microphone, _system, _cursor, slice);
            using var sample = MakeSample(_samples, frames, _cursor);
            _cursor += frames;
            send(sample);
        }
    }

    public void Dispose()
    {
        _disposing = true;
        _application?.Dispose();
        foreach (var device in _devices)
        {
            try { device.StopRecording(); }
            catch (Exception) { /* A disconnected endpoint is already stopped. */ }
            device.Dispose();
        }
        _selected?.Dispose();
    }
}

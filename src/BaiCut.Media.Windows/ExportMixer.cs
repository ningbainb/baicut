using System.Runtime.InteropServices;
using BaiCut.Core;
using Vortice.MediaFoundation;
using static Vortice.MediaFoundation.MediaFactory;
using Keys = Vortice.MediaFoundation.MediaTypeAttributeKeys;

namespace BaiCut.Media.Windows;

// Independent source clocks for camera audio, narration and system stems.
// Read and mix only the next block. No uncompressed movie-length audio cache.
internal sealed class ExportMixer : IDisposable
{
    internal sealed record SpanInfo(string Path, long Begin, long End, long Offset, double Volume,LayerType? Role=null,bool Level=false);
    private const int Rate = 48_000;
    private const int Block = 2048;
    private readonly SpanInfo[] _plan;
    private readonly List<Reader> _active = [];
    private readonly Dictionary<string,int> _lead = new(StringComparer.OrdinalIgnoreCase);
    private readonly float[] _mix = new float[Block * 2];
    private readonly short[] _pcm = new short[Block * 2];
    private int _next;
    private long _written;

    internal static SpanInfo[] Prepare(EditSnapshot edit, IReadOnlyDictionary<Guid,VideoAsset> videos,
        IReadOnlyDictionary<Guid,StudioTrack> tracks, string? sfx)
    {
        var result = new List<SpanInfo>();
        void Add(string path, long start, long duration, long offset, double volume,LayerType? role=null)
        {
            if (duration <= 0 || start >= edit.Duration) return;
            long begin = ExportGrid.AudioAt(start), end = ExportGrid.AudioAt(Math.Min(edit.Duration, start + duration));
            if (end > begin) result.Add(new(path, begin, end, ExportGrid.AudioAt(offset),volume,role,edit.Sounds.Adaptive));
        }
        for (int i = 0; i < edit.Clips.Count; i++)
        {
            var clip = edit.Clips[i];
            var video = videos[clip.SourceId];
            if (!video.HasAudio) continue;
            // Text-only splits must not re-open and preroll the same AAC
            // stream hundreds of times, or accumulate a sample at each cut.
            long begin=edit.At(i), length=clip.Length;
            while (i+1<edit.Clips.Count && edit.Clips[i+1] is { } next &&
                   next.SourceId==clip.SourceId && next.Start==clip.Start+length && next.Volume==clip.Volume)
            {
                length+=next.Length;
                ++i;
            }
            Add(video.Path,begin,length,clip.Start,clip.Volume,LayerType.Video);
        }
        foreach (var layer in LayerLanes.PlaybackRuns(edit.Layers))
        {
            if (layer.Card != null || layer.Kind == LayerType.Photo) continue;
            var track = tracks[layer.MediaId];
            if (track.HasAudio)
                Add(track.Source, layer.Start, Math.Min(layer.Length,track.Duration-layer.Offset),layer.Offset,layer.Volume,layer.Kind);
        }
        if (sfx != null) Add(sfx, 0, edit.Duration, 0, 1);
        return result.OrderBy(x=>x.Begin).ToArray();
    }

    private readonly bool _level;
    public ExportMixer(SpanInfo[] plan,CancellationToken token=default)
    {
        _level=plan.Any(s=>s.Level);
        _plan=_level?AudioCalibration.Adjust(plan,token):plan;
    }

    internal void Seek(long frame)
    {
        Dispose();_next=0;_written=frame;
    }

    internal void Read(Span<short> output,CancellationToken token)
    {
        if(output.Length>_pcm.Length||(output.Length&1)!=0)throw new ArgumentException("Invalid audio block.");
        int count=output.Length/2;
        Fill(count,token);
        _pcm.AsSpan(0,output.Length).CopyTo(output);
        _written+=count;
    }

    private void Fill(int count,CancellationToken token)
    {
        var mix = _mix.AsSpan(0, count * 2);
        mix.Clear();
        while (_next < _plan.Length && _plan[_next].Begin < _written + count)
        {
            var span = _plan[_next++];
            if (span.Volume<=0 || span.End<=_written)continue;
            if(span.Begin<_written)span=span with{Begin=_written,Offset=span.Offset+_written-span.Begin};
            if (!_lead.TryGetValue(span.Path,out int delay))
                _lead[span.Path]=delay=Mp4Movie.AudioLead(span.Path);
            _active.Add(new Reader(span,delay));
        }
        for (int n = _active.Count - 1; n >= 0; n--)
        {
            var track = _active[n];
            long start = Math.Max(_written, track.Source.Begin);
            long stop = Math.Min(_written + count, track.Source.End);
            if (stop > start) track.Mix(start, mix.Slice((int)(start-_written)*2, (int)(stop-start)*2), token);
            if (track.Source.End <= _written + count)
            {
                track.Dispose();
                _active.RemoveAt(n);
            }
        }
        for (int i = 0; i < mix.Length; ++i)
            _pcm[i] = (short)Math.Clamp(MathF.Round(_level?32767*LoudnessMeter.Limit(mix[i]/32767):mix[i]), short.MinValue, short.MaxValue);
    }

    public void Through(long time, Action<IMFSample> send, CancellationToken token)
    {
        long end = ExportGrid.AudioAt(time);
        while (_written < end)
        {
            token.ThrowIfCancellationRequested();
            int count = (int)Math.Min(Block, end - _written);
            Fill(count,token);
            using var sample = SessionAudio.MakeSample(_pcm, count, _written);
            send(sample);
            _written += count;
        }
    }

    internal sealed class Reader : IDisposable
    {
        private const SourceReaderIndex Stream = SourceReaderIndex.FirstAudioStream;
        private readonly IMFSourceReader _reader;
        public SpanInfo Source { get; }
        private short[] _current = [];
        private long _start, _end;
        private bool _eof, _first=true;
        public bool Finished=>_eof;
        private int _lead;

        public Reader(SpanInfo source,int? lead=null)
        {
            Source = source;
            _lead=lead??Mp4Movie.AudioLead(source.Path);
            _reader = MFCreateSourceReaderFromURL(source.Path, null);
            try
            {
                _reader.SetStreamSelection(SourceReaderIndex.AllStreams,false);
                _reader.SetStreamSelection(Stream,true);
                using var type = MFCreateMediaType();
                type.Set(Keys.MajorType, MediaTypeGuids.Audio).CheckError();
                type.Set(Keys.Subtype, AudioFormatGuids.Pcm).CheckError();
                type.Set(Keys.AudioBitsPerSample, 16u).CheckError();
                type.Set(Keys.AudioSamplesPerSecond, (uint)Rate).CheckError();
                type.Set(Keys.AudioNumChannels, 2u).CheckError();
                type.Set(Keys.AudioBlockAlignment, 4u).CheckError();
                type.Set(Keys.AudioAvgBytesPerSecond, 4u*Rate).CheckError();
                _reader.SetCurrentMediaType(Stream,type);
                using var actual = _reader.GetCurrentMediaType(Stream);
                if (actual.GetUInt32(Keys.AudioNumChannels) != 2 || actual.GetUInt32(Keys.AudioBitsPerSample) != 16 ||
                    actual.GetUInt32(Keys.AudioSamplesPerSecond) != Rate || actual.GetGUID(Keys.Subtype) != AudioFormatGuids.Pcm)
                    throw new NotSupportedException("Unsupported audio format.");
                // Decode a short preroll so the AAC overlap window is warm on a cut.
                if (source.Offset > Rate / 2)
                    _reader.SetCurrentPosition((source.Offset + _lead - Rate / 2) * TimeSpan.TicksPerSecond / Rate);
            }
            catch { _reader.Dispose(); throw; }
        }

        private bool Read(CancellationToken token)
        {
            while (!_eof)
            {
                token.ThrowIfCancellationRequested();
                using var sample = _reader.ReadSample(Stream, SourceReaderControlFlag.None, out _, out var flags, out long stamp);
                if ((flags & (SourceReaderFlag.Error | SourceReaderFlag.CurrentMediaTypeChanged)) != 0)
                    throw new InvalidDataException("Audio format changed.");
                _eof = (flags & SourceReaderFlag.EndOfStream) != 0;
                if (sample == null) continue;
                using var buffer = sample.ConvertToContiguousBuffer();
                buffer.Lock(out var address, out _, out int bytes);
                try
                {
                    if (bytes <= 0 || bytes > 4*1024*1024 || (bytes & 3) != 0)
                        throw new InvalidDataException("Invalid audio block.");
                    if (_current.Length < bytes / 2) _current = new short[bytes / 2];
                    Marshal.Copy(address, _current, 0, bytes/2);
                }
                finally { buffer.Unlock(); }
                long begin = (long)Math.Round(stamp * (Rate / (double)TimeSpan.TicksPerSecond));
                // In a stream that already carries negative preroll PTS,
                // the reader itself has applied the presentation edit.
                if (_first && Source.Offset <= Rate/2 && begin != 0) _lead=0;
                _first=false;
                begin-=_lead;
                _start = Math.Abs(begin - _end) <= 1 ? _end : begin;
                _end = _start + bytes / 4;
                return true;
            }
            return false;
        }

        public void Mix(long at, Span<float> target, CancellationToken token)
        {
            long cursor = at - Source.Begin + Source.Offset;
            float volume = (float)Source.Volume;
            while (!target.IsEmpty)
            {
                while (cursor >= _end)
                    if (!Read(token)) return;
                if (cursor < _start)
                {
                    int gap = (int)Math.Min(target.Length / 2, _start - cursor);
                    target = target[(gap * 2)..];
                    cursor += gap;
                    continue;
                }
                int first = (int)(cursor - _start) * 2;
                int samples = (int)Math.Min(target.Length / 2, _end - cursor) * 2;
                for (int i = 0; i < samples; i++) target[i] += volume * _current[first + i];
                cursor += samples / 2;
                target = target[samples..];
            }
        }

        public void Dispose() => _reader.Dispose();
    }

    public void Dispose()
    {
        foreach (var track in _active) track.Dispose();
        _active.Clear();
    }
}

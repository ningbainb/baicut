using System.Security.Cryptography;
using System.Buffers.Binary;
using BaiCut.Core;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using Windows.Media.Editing;
using Windows.Storage;

namespace BaiCut.Media.Windows;

/// <summary>
/// Manages cached procedural interaction audio tracks and zero-leak live auditioning.
/// </summary>
public static class InteractionAudio
{
    private static readonly Lock AuditionGate = new();
    private static WasapiOut? _waveOut;
    private static WaveStream? _reader;
    private static MemoryStream? _stream;
    public static string? AuditioningPath { get; private set; }

    public static async Task<bool> AttachAsync(MediaComposition sequence, EditSnapshot edit, IReadOnlyDictionary<Guid, VideoAsset> files, CancellationToken token = default)
    {
        string? path = await Soundtrack(edit, files, token).ConfigureAwait(false);
        if(path == null) return false;
        var file = await StorageFile.GetFileFromPathAsync(path);
        var track = await BackgroundAudioTrack.CreateFromFileAsync(file);
        track.Volume = 1.0;
        sequence.BackgroundAudioTracks.Add(track);
        return true;
    }

    internal static async Task<string?> Soundtrack(EditSnapshot edit, IReadOnlyDictionary<Guid, VideoAsset> files,
        CancellationToken token)
    {
        if (!edit.Sounds.Enabled&&!edit.Layers.Any(l=>l.Card?.Art is {Sound:not TitleSound.None,Volume:>0})) return null;
        var cues = await Task.Run(() => InteractionSoundSynth.CollectCues(
            edit,
            id => files.TryGetValue(id, out var a) ? a.Pointer?.Samples : null,
            clip =>
            {
                if (!files.TryGetValue(clip.SourceId, out var a) || a.Pointer is not { } ptr) return null;
                return ptr.For(clip).Shots;
            },id=>files.TryGetValue(id,out var source)?source.Keys:null),token).ConfigureAwait(false);
        if (cues.Count == 0) return null;

        string path = await Task.Run(() => PrepareMix(edit,cues,token),token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return path;
    }

    // Cache by the render inputs. Revisiting an edit no longer synthesizes and hashes
    // a full recording before the code can discover the exact same sound in the cache.
    private static string PrepareMix(EditSnapshot edit,IReadOnlyList<InteractionCue> cues,CancellationToken token)
    {
        using var key = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var mix = edit.Sounds;
        Span<byte> stamp = stackalloc byte[24];
        stamp.Clear();
        BinaryPrimitives.WriteInt64LittleEndian(stamp,edit.Duration);
        stamp[8]=3;
        stamp[9]=(byte)mix.ClickVoice; stamp[10]=(byte)mix.MotionVoice;
        stamp[11]=(byte)mix.ClickVolume; stamp[12]=(byte)mix.MotionVolume;
        stamp[13]=(byte)(mix.ClickEnabled ? 1 : 0); stamp[14]=(byte)(mix.MotionEnabled ? 1 : 0);
        key.AppendData(stamp);
        foreach (var cue in cues)
        {
            BinaryPrimitives.WriteInt64LittleEndian(stamp,cue.Tick);
            BinaryPrimitives.WriteDoubleLittleEndian(stamp[8..],cue.Gain);
            stamp[16]=(byte)cue.Kind;
            stamp[17]=(byte)cue.Voice;key.AppendData(stamp[..18]);
        }
        token.ThrowIfCancellationRequested();
        string hash = Convert.ToHexString(key.GetHashAndReset())[..32].ToLowerInvariant();
        string folder = Path.Combine(AppStorage.Home, "SoundCache");
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder,$"sfx-{hash}.wav");
        if (File.Exists(path)) return path;
        string tmp = Path.Combine(folder,$".sfx-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var output = new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536))
                InteractionSoundSynth.WriteWave(output,edit.Duration,cues,mix,token);
            try { File.Move(tmp,path,false); } catch (IOException) when (File.Exists(path)) { }
            PruneCache(folder,16);
            return path;
        }
        finally { try { File.Delete(tmp); } catch(IOException) { } }
    }

    public static void Audition(bool isMotion, int voice, int volume,bool typing=false)
    {
        StopAudition();
        if (volume <= 0) return;
        byte[] wav =typing?InteractionSoundSynth.RenderWav(90000,
            new long[]{3700,18100,23600,30200,52400,61100}.Select(t=>new InteractionCue(t,InteractionCueKind.Typing,volume/100d,voice+1)).ToArray(),
            new(){Typing=(TypingVoice)(voice+1),TypingVolume=volume})!:InteractionSoundSynth.RenderAuditionWav(isMotion, voice, volume);
        MemoryStream? stream = null;
        WaveFileReader? reader = null;
        WasapiOut? output = null;
        try
        {
            stream = new MemoryStream(wav, writable: false);
            reader = new WaveFileReader(stream);
            output = new WasapiOut(AudioClientShareMode.Shared, 80);
            var captured = output;
            output.PlaybackStopped += (_, _) =>
            {
                (WasapiOut? o, WaveStream? r, MemoryStream? s) detached = default;
                lock (AuditionGate)
                {
                    if (ReferenceEquals(_waveOut, captured)) detached = DetachLocked();
                }
                DisposeHandles(detached.o, detached.r, detached.s);
            };
            lock (AuditionGate)
            {
                _stream = stream;
                _reader = reader;
                _waveOut = output;
            }
            output.Init(reader);
            output.Play();
        }
        catch (Exception)
        {
            (WasapiOut? o, WaveStream? r, MemoryStream? s) detached = default;
            lock (AuditionGate)
            {
                if (output != null && ReferenceEquals(_waveOut, output)) detached = DetachLocked();
            }
            if (detached.o != null || detached.r != null || detached.s != null)
                DisposeHandles(detached.o, detached.r, detached.s);
            else
                DisposeHandles(output, reader, stream);
        }
    }

    public static bool AuditionFile(string path, Action? onStopped = null)
    {
        if (AuditioningPath != null && string.Equals(AuditioningPath, path, StringComparison.OrdinalIgnoreCase))
        {
            StopAudition();
            return false;
        }
        StopAudition();
        if (!File.Exists(path)) return false;
        MediaFoundationReader? reader = null;
        WasapiOut? output = null;
        try
        {
            reader = new MediaFoundationReader(path);
            output = new WasapiOut(AudioClientShareMode.Shared, 80);
            var captured = output;
            output.PlaybackStopped += (_, _) =>
            {
                bool notify;
                (WasapiOut? o, WaveStream? r, MemoryStream? s) detached = default;
                lock (AuditionGate)
                {
                    notify = ReferenceEquals(_waveOut, captured);
                    if (notify) detached = DetachLocked();
                }
                DisposeHandles(detached.o, detached.r, detached.s);
                if (notify) onStopped?.Invoke();
            };
            lock (AuditionGate)
            {
                _reader = reader;
                _waveOut = output;
                AuditioningPath = path;
            }
            output.Init(reader);
            output.Play();
            return true;
        }
        catch (Exception)
        {
            (WasapiOut? o, WaveStream? r, MemoryStream? s) detached = default;
            lock (AuditionGate)
            {
                if (output != null && ReferenceEquals(_waveOut, output)) detached = DetachLocked();
            }
            if (detached.o != null || detached.r != null || detached.s != null)
                DisposeHandles(detached.o, detached.r, detached.s);
            else
                DisposeHandles(output, reader, null);
            return false;
        }
    }

    public static void StopAudition()
    {
        (WasapiOut? o, WaveStream? r, MemoryStream? s) detached;
        lock (AuditionGate) detached = DetachLocked();
        DisposeHandles(detached.o, detached.r, detached.s);
    }

    private static (WasapiOut? Output, WaveStream? Reader, MemoryStream? Stream) DetachLocked()
    {
        var tuple = (_waveOut, _reader, _stream);
        _waveOut = null;
        _reader = null;
        _stream = null;
        AuditioningPath = null;
        return tuple;
    }

    private static void DisposeHandles(WasapiOut? output, WaveStream? reader, MemoryStream? stream)
    {
        try { output?.Stop(); } catch { }
        try { output?.Dispose(); } catch { }
        try { reader?.Dispose(); } catch { }
        try { stream?.Dispose(); } catch { }
    }

    private static void PruneCache(string folder, int keep)
    {
        try
        {
            var files = new DirectoryInfo(folder).GetFiles("sfx-*.wav")
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .ToArray();
            long total = 0;
            for (int i = 0; i < files.Length; ++i)
            {
                var f = files[i];
                total += f.Length;
                if (i == 0 || (i < keep && total <= 512L * 1024 * 1024)) continue;
                try { f.Delete(); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
        catch (IOException) { }
    }
}

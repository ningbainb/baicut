using System.Buffers.Binary;

namespace BaiCut.Core;

public enum InteractionCueKind { Click, MotionPush, MotionRelease, Title, Typing }
public readonly record struct InteractionCue(long Tick, InteractionCueKind Kind, double Gain = 1.0,int Voice=0);

/// <summary>
/// Pure-C# studio DSP synthesizer for interaction sounds (clicks and camera zoom sweeps).
/// Produces 24 kHz stereo 16-bit PCM WAV with zero bundled audio asset bloat.
/// </summary>
public static class InteractionSoundSynth
{
    public const int SampleRate = 24_000;
    private const int Channels = 2;
    private const double TicksPerSecond = 90_000d;
    private const long DoubleClickTicks = 23_400; // 260 ms

    public static List<InteractionCue> CollectCues(
        EditSnapshot edit,
        Func<Guid, IReadOnlyList<PointerSample>?> pointerLookup,
        Func<EditClip, IReadOnlyList<LensShot>?> shotLookup,
        Func<Guid,IReadOnlyList<KeyboardEvent>?>? keys=null)
    {
        var cues = new List<InteractionCue>();
        var sounds = edit.Sounds;
        foreach(var layer in edit.Layers)
        {
            if(layer.Card?.Art is not {Sound:not TitleSound.None,Volume:>0} art)continue;
            void Hit(double at,double gain)
            {
                long local=(long)Math.Round(at*90000)-layer.Offset;
                if(local>=0&&local<layer.Length)
                    cues.Add(new(layer.Start+local,InteractionCueKind.Title,art.Volume*.01*gain,(int)art.Sound));
            }
            switch(art.Sound)
            {
                case TitleSound.Type:for(int k=0;k<16;k++)Hit(.17+2.21*k/16,.56+.27*Math.Sin(7*k));break;
                case TitleSound.Countdown:Hit(.02,.85);Hit(1.12,.85);Hit(2.22,.85);break;
                case TitleSound.Tap:Hit(.16,.81);Hit(.54,.76);Hit(.92,.68);break;
                case TitleSound.Spring:Hit(.035,.84);Hit(.24,.39);break;
                case TitleSound.Flash:Hit(.14,.95);Hit(.222,.71);break;
                default:Hit(.032,1);break;
            }
        }
        if(sounds.Typing!=TypingVoice.Off&&sounds.TypingVolume>0&&keys!=null)
        {
            var windows=edit.Keys.Edits;
            int at=0;
            foreach(var k in KeyboardHintTrack.BuildTimelineEvents(edit,keys))
            {
                if(k.Activity!=KeyboardActivity.Typing)continue;
                if(windows!=null)
                {
                    while(at<windows.Count&&windows[at].End<=k.Tick)at++;
                    if(at>=windows.Count)break;
                    if(windows[at].Muted||windows[at].Activity!=KeyboardActivity.Typing||windows[at].Start>k.Tick)continue;
                }
                cues.Add(new(k.Tick,InteractionCueKind.Typing,sounds.TypingVolume*.01,(int)sounds.Typing));
            }
        }
        if(!sounds.ClickEnabled&&!sounds.MotionEnabled||edit.Clips.Count==0)
        {cues.Sort((a,b)=>a.Tick.CompareTo(b.Tick));return cues;}

        // Walk consecutive runs matching EditorMedia.Consecutive so split seams don't double-trigger.
        var runs = new List<(EditClip Clip, long TimelineStart)>();
        long cursor = 0;
        var prior = edit.Clips[0];
        long runStart = 0;
        for (int i = 1; i < edit.Clips.Count; i++)
        {
            var cut = edit.Clips[i];
            if (prior.SourceId == cut.SourceId && prior.Volume == cut.Volume &&
                PointerLook.Same(prior.Pointer, cut.Pointer) && prior.Start + prior.Length == cut.Start)
            {
                prior = prior with { Length = prior.Length + cut.Length };
            }
            else
            {
                runs.Add((prior, runStart));
                cursor += prior.Length;
                runStart = cursor;
                prior = cut;
            }
        }
        runs.Add((prior, runStart));

        long lastClickTick = -DoubleClickTicks * 2;
        foreach (var (clip, start) in runs)
        {
            long clipEnd = clip.Start + clip.Length;
            if (sounds.ClickEnabled && pointerLookup(clip.SourceId) is { Count: > 0 } samples)
            {
                int lo = 0, hi = samples.Count;
                while (lo < hi)
                {
                    int mid = lo + (hi - lo) / 2;
                    if (samples[mid].Tick < clip.Start) lo = mid + 1; else hi = mid;
                }
                for (int n = lo; n < samples.Count && samples[n].Tick < clipEnd; n++)
                {
                    var s = samples[n];
                    if (!s.Visible || !s.Click) continue;
                    long outTick = start + (s.Tick - clip.Start);
                    double gain = (outTick - lastClickTick) < DoubleClickTicks ? 0.72 : 1.0;
                    lastClickTick = outTick;
                    cues.Add(new InteractionCue(outTick, InteractionCueKind.Click, gain));
                }
            }

            // Motion sweeps only accompany discrete Clicks/Fixed shots; stay quiet on Continuous or CursorOnly.
            if (sounds.MotionEnabled && clip.Pointer is { Mode: LensMode.Clicks or LensMode.Fixed })
            {
                var shots = shotLookup(clip);
                if (shots is { Count: > 0 })
                {
                    foreach (var shot in shots)
                    {
                        if (shot.Disabled) continue;
                        if (shot.Begin >= 0 && shot.Begin < clip.Length)
                            cues.Add(new InteractionCue(start + shot.Begin, InteractionCueKind.MotionPush, 1.0));
                        if (shot.End > shot.Begin && shot.End < clip.Length)
                            cues.Add(new InteractionCue(start + shot.End, InteractionCueKind.MotionRelease, 0.9));
                    }
                }
            }
        }

        cues.Sort((a, b) => a.Tick.CompareTo(b.Tick));
        return cues;
    }

    public static byte[]? RenderWav(long durationTicks, IReadOnlyList<InteractionCue> cues, InteractionSoundLook look)
    {
        look.Validate();
        if ((!look.Enabled&&!cues.Any(x=>x.Kind==InteractionCueKind.Title)) || durationTicks <= 0 || cues.Count == 0) return null;

        int totalFrames = (int)Math.Clamp((long)Math.Ceiling(durationTicks * SampleRate / TicksPerSecond), 1, SampleRate * 3600L * 2);
        var mixL = new float[totalFrames];
        var mixR = new float[totalFrames];

        foreach (var cue in cues)
        {
            if (cue.Tick < 0 || cue.Gain <= 0) continue;
            int offset = (int)(cue.Tick * SampleRate / TicksPerSecond);
            if (offset >= totalFrames) continue;

            if (cue.Kind is InteractionCueKind.Title or InteractionCueKind.Typing)
                MixAccent(mixL,mixR,offset,cue,0);
            else if (cue.Kind == InteractionCueKind.Click && look.ClickEnabled && look.ClickVolume > 0)
            {
                float vol = (float)(look.ClickVolume / 100d * cue.Gain);
                double pitch = PitchJitter(cue.Tick);
                MixClick(mixL, mixR, offset, look.ClickVoice, vol, pitch);
            }
            else if (cue.Kind is InteractionCueKind.MotionPush or InteractionCueKind.MotionRelease &&
                     look.MotionEnabled && look.MotionVolume > 0)
            {
                float vol = (float)(look.MotionVolume / 100d * cue.Gain);
                bool push = cue.Kind == InteractionCueKind.MotionPush;
                MixMotion(mixL, mixR, offset, look.MotionVoice, push, vol);
            }
        }

        return EncodeWav(mixL, mixR);
    }

    public static byte[] RenderAuditionWav(bool isMotion, int voice, int volume)
    {
        int totalFrames = SampleRate; // 1.0 s audition clip
        var mixL = new float[totalFrames];
        var mixR = new float[totalFrames];
        float vol = Math.Clamp(volume, 0, 100) / 100f;
        if (vol <= 0) return EncodeWav(mixL, mixR);

        if (isMotion)
        {
            var mv = Enum.IsDefined((MotionSoundVoice)voice) ? (MotionSoundVoice)voice : MotionSoundVoice.Bass;
            MixMotion(mixL, mixR, (int)(SampleRate * 0.04), mv, push: true, vol);
            MixMotion(mixL, mixR, (int)(SampleRate * 0.56), mv, push: false, vol * 0.9f);
        }
        else
        {
            var cv = Enum.IsDefined((ClickSoundVoice)voice) ? (ClickSoundVoice)voice : ClickSoundVoice.Quiet;
            MixClick(mixL, mixR, (int)(SampleRate * 0.08), cv, vol, 1.0);
            MixClick(mixL, mixR, (int)(SampleRate * 0.42), cv, vol, 1.02);
            MixClick(mixL, mixR, (int)(SampleRate * 0.58), cv, vol * 0.72f, 0.98);
        }
        return EncodeWav(mixL, mixR);
    }

    private static void MixAccent(float[] left,float[] right,int offset,InteractionCue cue,int origin)
    {
        var sound=cue.Kind==InteractionCueKind.Title?(TitleSound)cue.Voice:TitleSound.Type;
        var typing=cue.Kind==InteractionCueKind.Typing?(TypingVoice)cue.Voice:TypingVoice.Typewriter;
        double pitch=PitchJitter(cue.Tick);
        var volume=(float)cue.Gain;
        if(sound==TitleSound.Air)MixMotion(left,right,offset,MotionSoundVoice.Soft,true,volume,origin);
        else if(sound==TitleSound.Type)
        {
            var click=typing switch {TypingVoice.Laptop=>ClickSoundVoice.Trackpad,TypingVoice.Soft=>ClickSoundVoice.Quiet,_=>ClickSoundVoice.Crisp};
            MixClick(left,right,offset,click,volume,pitch*(typing==TypingVoice.Laptop?1.67:.89),origin);
            if(typing is TypingVoice.Mechanical or TypingVoice.Typewriter)
                MixClick(left,right,offset+(typing==TypingVoice.Mechanical?295:501),ClickSoundVoice.Trackpad,
                    volume*.77f,pitch*(typing==TypingVoice.Mechanical?1.38:.88),origin);
        }
        else
        {
            var voice=sound switch{TitleSound.Stamp=>ClickSoundVoice.Trackpad,TitleSound.Tap=>ClickSoundVoice.Quiet,_=>ClickSoundVoice.Crisp};
            MixClick(left,right,offset,voice,volume,pitch*(sound==TitleSound.Stamp?.78:1),origin);
            if(sound is TitleSound.Spring or TitleSound.Countdown or TitleSound.Stamp or TitleSound.Film or TitleSound.Flash)
            {
                uint rng=12345;
                int frames=sound is TitleSound.Film?6230:3990;
                for(int k=0;k<frames&&offset+k<left.Length;k++)
                {
                    double t=k/(double)SampleRate;rng=unchecked(rng*1664525u+1013904223u);
                    double sample=sound switch
                    {
                        TitleSound.Spring=>Math.Sin(Math.Tau*(210+85*Math.Sin(28*t))*t)*.45,
                        TitleSound.Countdown=>Math.Sin(954*Math.Tau*t)*.32,
                        TitleSound.Stamp=>Math.Sin(77*Math.Tau*t)*.61,
                        _=>(rng/(double)uint.MaxValue-.5)*(sound==TitleSound.Flash?.48:.28)
                    };
                    float amplitude=(float)(Math.Min(1,k/18d)*Math.Exp(-t*24)*sample*volume);
                    left[offset+k]+=amplitude;right[offset+k]+=amplitude;
                }
            }
        }
    }

    private static double PitchJitter(long tick)
    {
        // Deterministic golden-ratio spread in [0.96, 1.04].
        double frac = ((tick / 90d) * 0.6180339887498949) % 1.0;
        if (frac < 0) frac += 1.0;
        return 0.96 + frac * 0.08;
    }

    private static void MixClick(float[] mixL, float[] mixR, int offset, ClickSoundVoice voice, float volume, double pitch, int origin = 0)
    {
        int frames = voice switch
        {
            ClickSoundVoice.Crisp => (int)(SampleRate * 0.038),
            ClickSoundVoice.Trackpad => (int)(SampleRate * 0.055),
            _ => (int)(SampleRate * 0.045)
        };
        int end = Math.Min(mixL.Length, offset + frames);
        uint seed = (uint)((offset + origin) * 2654435761u ^ 0x9E3779B9u);
        for (int i = offset; i < end; i++)
        {
            int idx = i - offset;
            double t = idx / (double)SampleRate;
            // Fast linear attack (0.6 ms) avoids digital edge clicks.
            double atk = Math.Min(1.0, t / 0.0006);
            // Tiny deterministic LCG noise burst for tactile realism.
            seed = seed * 1664525u + 1013904223u;
            double noise = ((seed >> 9) / 4194304.0 - 1.0);

            double sample = voice switch
            {
                ClickSoundVoice.Crisp =>
                    (0.55 * Math.Sin(2 * Math.PI * 1120 * pitch * t) * Math.Exp(-t * 165) +
                     0.38 * Math.Sin(2 * Math.PI * 3150 * pitch * t) * Math.Exp(-t * 280) +
                     0.22 * noise * Math.Exp(-t * 420)) * 0.68,
                ClickSoundVoice.Trackpad =>
                    (0.68 * Math.Sin(2 * Math.PI * (155 - 35 * Math.Min(1, t * 25)) * pitch * t) * Math.Exp(-t * 95) +
                     0.26 * Math.Sin(2 * Math.PI * 860 * pitch * t) * Math.Exp(-t * 240) +
                     0.10 * noise * Math.Exp(-t * 360)) * 0.72,
                _ => // Quiet damped micro-switch
                    (0.62 * Math.Sin(2 * Math.PI * 420 * pitch * t) * Math.Exp(-t * 140) +
                     0.26 * Math.Sin(2 * Math.PI * 1420 * pitch * t) * Math.Exp(-t * 245) +
                     0.12 * noise * Math.Exp(-t * 380)) * 0.62
            };

            float s = (float)(sample * atk * volume);
            // Subtle stereo micro-width so clicks sit softly behind voiceover.
            mixL[i] += s * 1.0f;
            mixR[i] += s * 0.96f;
        }
    }

    private static void MixMotion(float[] mixL, float[] mixR, int offset, MotionSoundVoice voice, bool push, float volume, int origin = 0)
    {
        double duration = (voice, push) switch
        {
            (MotionSoundVoice.Bass, true) => 0.42,
            (MotionSoundVoice.Bass, false) => 0.32,
            (MotionSoundVoice.Soft, true) => 0.36,
            _ => 0.28
        };
        int frames = (int)(SampleRate * duration);
        int end = Math.Min(mixL.Length, offset + frames);
        double lp1 = 0, lp2 = 0, phase = 0;
        uint seed = (uint)((origin + offset + (push ? 17 : 73)) * 2246822519u);

        for (int i = offset; i < end; i++)
        {
            int idx = i - offset;
            double u = idx / (double)Math.Max(1, frames - 1);
            // Smooth swell peaking ~55% for push, ~38% for release.
            double peak = push ? 0.55 : 0.38;
            double env = u < peak
                ? Math.Pow(Math.Sin(u / peak * Math.PI * 0.5), 1.7)
                : Math.Pow(Math.Sin((1 - u) / (1 - peak) * Math.PI * 0.5), 2.1);

            seed = seed * 1664525u + 1013904223u;
            double white = ((seed >> 9) / 4194304.0 - 1.0);

            double sample;
            if (voice == MotionSoundVoice.Bass)
            {
                double f = push ? (72 + 54 * u) : (124 - 50 * u);
                phase += 2 * Math.PI * f / SampleRate;
                double cutoff = push ? (0.045 + 0.08 * u) : (0.115 - 0.065 * u);
                lp1 += cutoff * (white - lp1);
                lp2 += cutoff * (lp1 - lp2);
                double body = Math.Sin(phase) * 0.52 + Math.Sin(phase * 2) * 0.12;
                double air = lp2 * 1.15;
                sample = (body + air) * env * 0.42;
            }
            else
            {
                double f = push ? (180 + 190 * u) : (320 - 150 * u);
                phase += 2 * Math.PI * f / SampleRate;
                double cutoff = push ? (0.08 + 0.15 * u) : (0.21 - 0.13 * u);
                lp1 += cutoff * (white - lp1);
                lp2 += cutoff * (lp1 - lp2);
                sample = (Math.Sin(phase) * 0.16 + lp2 * 1.35) * env * 0.34;
            }

            // Gentle left-to-right stereo motion on push, reverse on release.
            double pan = push ? (0.9 + 0.2 * u) : (1.1 - 0.2 * u);
            mixL[i] += (float)(sample * volume * (2.0 - pan) * 0.5 * 1.15);
            mixR[i] += (float)(sample * volume * pan * 0.5 * 1.15);
        }
    }

    // Sorted cues only. A 500 ms history covers the longest release (420 ms).
    // Keep one half-second of stereo and its tail in RAM even on multi-hour takes.
    public static void WriteWave(Stream sink, long duration, IReadOnlyList<InteractionCue> cues,
        InteractionSoundLook look, CancellationToken token = default)
    {
        look.Validate();
        if (duration <= 0 || duration > 90000L * 5 * 3600) throw new InvalidDataException("操作音轨时长超出 WAV 范围。");
        int total = checked((int)((duration * SampleRate + 89999) / 90000));
        Span<byte> header = stackalloc byte[44];
        Header(header,checked(total*4));
        sink.Write(header);
        const int block = SampleRate / 2;
        var left = new float[block*2];
        var right = new float[block*2];
        var bytes = new byte[block*4];
        int next = 0;
        bool tail = false;
        for (int at = 0; at < total; at += block)
        {
            token.ThrowIfCancellationRequested();
            int count = Math.Min(total-at,block);
            bool touched = false;
            while (next < cues.Count)
            {
                var cue = cues[next];
                if (cue.Tick >= duration) break;
                if (cue.Tick < 0 || cue.Gain <= 0) { next++; continue; }
                int local = (int)(cue.Tick*SampleRate/90000)-at;
                if (local >= count) break;
                if (local < 0) throw new InvalidDataException("音效事件需按时间排列。");
                next++;
                if(cue.Kind is InteractionCueKind.Title or InteractionCueKind.Typing)MixAccent(left,right,local,cue,at);
                else if (cue.Kind == InteractionCueKind.Click && look.ClickEnabled)
                    MixClick(left,right,local,look.ClickVoice,(float)(look.ClickVolume/100d*cue.Gain),PitchJitter(cue.Tick),at);
                else if (cue.Kind != InteractionCueKind.Click && look.MotionEnabled)
                    MixMotion(left,right,local,look.MotionVoice,cue.Kind == InteractionCueKind.MotionPush,(float)(look.MotionVolume/100d*cue.Gain),at);
                touched = true;
            }
            if (touched || tail)
            {
                EncodeSamples(bytes,left,right,count);
                sink.Write(bytes,0,count*4);
                Array.Copy(left,block,left,0,block); Array.Clear(left,block,block);
                Array.Copy(right,block,right,0,block); Array.Clear(right,block,block);
            }
            else if (sink.CanSeek && at+count < total) sink.Seek(count*4,SeekOrigin.Current);
            else { Array.Clear(bytes); sink.Write(bytes,0,count*4); }
            tail = touched;
        }
    }

    private static byte[] EncodeWav(float[] left, float[] right)
    {
        int frames = left.Length;
        int dataBytes = frames * Channels * 2;
        var wav = new byte[44 + dataBytes];
        Header(wav,dataBytes);
        EncodeSamples(wav.AsSpan(44),left,right,frames);
        return wav;
    }

    private static void Header(Span<byte> span,int dataBytes)
    {
        "RIFF"u8.CopyTo(span[..4]);
        BinaryPrimitives.WriteInt32LittleEndian(span[4..8], 36 + dataBytes);
        "WAVE"u8.CopyTo(span[8..12]);
        "fmt "u8.CopyTo(span[12..16]);
        BinaryPrimitives.WriteInt32LittleEndian(span[16..20], 16);
        BinaryPrimitives.WriteInt16LittleEndian(span[20..22], 1); // PCM
        BinaryPrimitives.WriteInt16LittleEndian(span[22..24], Channels);
        BinaryPrimitives.WriteInt32LittleEndian(span[24..28], SampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(span[28..32], SampleRate * Channels * 2);
        BinaryPrimitives.WriteInt16LittleEndian(span[32..34], Channels * 2);
        BinaryPrimitives.WriteInt16LittleEndian(span[34..36], 16);
        "data"u8.CopyTo(span[36..40]);
        BinaryPrimitives.WriteInt32LittleEndian(span[40..44], dataBytes);

    }

    private static void EncodeSamples(Span<byte> span,float[] left,float[] right,int frames)
    {
        int pos = 0;
        for (int i = 0; i < frames; i++)
        {
            short l = (short)Math.Clamp(Math.Round(Math.Tanh(left[i]) * 32767.0), short.MinValue, short.MaxValue);
            short r = (short)Math.Clamp(Math.Round(Math.Tanh(right[i]) * 32767.0), short.MinValue, short.MaxValue);
            BinaryPrimitives.WriteInt16LittleEndian(span[pos..(pos + 2)], l);
            BinaryPrimitives.WriteInt16LittleEndian(span[(pos + 2)..(pos + 4)], r);
            pos += 4;
        }
    }
}

namespace BaiCut.Core;

public readonly record struct SpeechStem(Guid Id, long Duration);

// Build a voice-only view. Keep the ordinary export mix and edit history untouched.
public static class SpeechMix
{
    public static EditSnapshot Select(EditSnapshot state, bool preferMic, IReadOnlyDictionary<Guid, SpeechStem> stems, bool mainSound)
    {
        var footage = state.Clips.ToArray();
        var layers = new List<LayerClip>();
        bool includeBackground = !mainSound && !state.Layers.Any(l => l.Volume > 0 && l.Kind is LayerType.Narration or LayerType.Mic or LayerType.SystemSound);
        foreach (var item in state.Layers)
        {
            if (item.Volume <= 0 || item.Card != null || item.Kind == LayerType.Photo || item.Kind == LayerType.SystemSound) continue;
            if (!includeBackground && item.Kind is LayerType.Audio or LayerType.Video) continue;
            layers.Add(item);
        }

        if (preferMic)
        {
            for (int i = 0; i < footage.Length; i++)
            {
                var clip = footage[i];
                if (clip.Volume <= 0 || !stems.TryGetValue(clip.SourceId, out var stem) || stem.Duration < clip.Start + clip.Length - 1800) continue;
                long at = state.At(i);
                var previous = layers.LastOrDefault();
                if (previous is { Kind: LayerType.Mic } && previous.MediaId == stem.Id && previous.Volume == clip.Volume &&
                    previous.Start + previous.Length == at && previous.Offset + previous.Length == clip.Start)
                    layers[^1] = previous with { Length = previous.Length + clip.Length };
                else layers.Add(new LayerClip(Guid.NewGuid(), LayerType.Mic, at, clip.Length, clip.Start, clip.Volume) { SharedSource = stem.Id });
                footage[i] = clip with { Volume = 0 };
            }
        }

        var voiced = TimeSpan90.Union(layers.Where(l => l.Kind == LayerType.Mic)
            .Select(l => new TimeSpan90(l.Start, l.Start + l.Length)), state.Duration);
        foreach (var system in state.Layers.Where(x => x.Kind == LayerType.SystemSound && x.Volume > 0))
        {
            if (!preferMic || voiced.Count == 0) { layers.Add(system); continue; }
            long cursor = system.Start, end = system.Start + system.Length;
            void Part(long until)
            {
                if (until > cursor) layers.Add(system with
                {
                    Id = Guid.NewGuid(),
                    SharedSource = system.MediaId,
                    Start = cursor,
                    Length = until - cursor,
                    Offset = system.Offset + cursor - system.Start
                });
            }
            foreach (var range in voiced)
            {
                if (range.End <= cursor) continue;
                if (range.Start >= end) break;
                Part(range.Start); cursor = range.End;
                if (cursor >= end) break;
            }
            Part(end);
        }
        var lengths = footage.GroupBy(c => c.SourceId).ToDictionary(g => g.Key, g => g.Max(c => c.Start + c.Length));
        return new(lengths, footage, state.Look, layers);
    }
}

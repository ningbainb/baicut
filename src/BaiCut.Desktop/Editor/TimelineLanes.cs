using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private static Border CueChipFace(double width, string label, bool active)
    {
        var cue = Tile(active ? Blue : 0xEBECEEu, 6);
        cue.Width = width; cue.Height = 25; cue.IsHitTestVisible = false;
        if (width > 29)
        {
            var title = Copy(label.Replace('\n', ' '), 11, active ? White : Text, active ? (ushort)630 : (ushort)520);
            title.Margin = new Thickness(9, 0, 7, 0);
            if (active)
            {
                var row = Matrix([4, -1, 4]); row.Padding = new Thickness(2, 0, 2, 0);
                foreach (int k in new[] { 0, 2 })
                {
                    var grip = Put(row, Tile(White, 1.5), k); grip.Width = 2; grip.Height = 11;
                }
                Put(row, title, 1).Margin = new Thickness(3, 0, 2, 0);
                cue.Child = row;
            }
            else cue.Child = title;
        }
        return cue;
    }
    private Border CueChip(double left, double width, string label, bool active) => Pin(_timeline, CueChipFace(width, label, active), left, 33);

    private long Snap(long at, CaptionCue? omit = null)
    {
        if (!_snapping || KeyIsDown(Windows.System.VirtualKey.Shift)) return at;
        long distance = (long)(Edit.Duration * 5 / Math.Max(1, _trackWidth));
        long closest = at;
        void Candidate(long t)
        {
            long d = Math.Abs(at - t); if (d <= distance) { distance = d; closest = t; }
        }
        int n = Edit.Find(at); Candidate(Edit.At(n)); Candidate(Edit.At(n) + Edit.Clips[n].Length);
        int i = Edit.Dialogue.Next(at);
        for (int j = Math.Max(0, i - 1); j < Math.Min(i + 2, Edit.Dialogue.Cues.Count); j++)
        {
            var c = Edit.Dialogue.Cues[j];
            if (c == omit) continue;
            Candidate(c.Start); Candidate(c.End);
        }
        return closest;
    }

    private bool ShowMotionLane => Ready && _tab == Inspector.Motion && Edit.Layers.Any(l => l.Card != null);
    private void DrawDialogueLane(EditSnapshot edit, double low, double high)
    {
        _cueFaces.Clear();
        if (ShowMotionLane)
        {
            foreach (var entry in edit.Layers.Where(a => a.Card != null))
            {
                double start = X(entry.Start), end = X(entry.Start + entry.Length);
                if (end < low || start > high) continue;
                bool primary = entry.Id == _chosenLayer;
                CueChip(start, Math.Max(2, end - start - 3), "✧   " + entry.Card!.Title, primary);
                if (primary) Pin(_timeline, new Border { Width = Math.Max(1, end - start), Height = 1.8, Background = ColorOf(Blue) }, start, 25);
            }
            return;
        }
        var cues = edit.Dialogue.Cues;
        var selected = _tab == Inspector.Captions ? CurrentCue?.Id : null;
        double last = -6;
        for (int i = edit.Dialogue.Next(T(low)); i < cues.Count; i++)
        {
            var cue = cues[i]; double x = X(cue.Start);
            if (x > high) break;
            bool chosen = selected == cue.Id;
            double w = Math.Max(2, X(cue.End) - x - 4);
            if (!chosen && w < 4 && x - last < 6) continue;
            last = x;
            var view = CueChip(x, w, cue.Text, chosen);
            view.Opacity = edit.Dialogue.Visible ? 1 : .45;
            _cueFaces[cue.Id] = view;
            if (chosen)
            {
                var line = Pin(_timeline, Tile(Blue, 1), x, 26); line.Width = w; line.Height = 1.5;
            }
        }
    }

    private void DrawCameraSpan(EditClip clip, double left, double width, long offset)
    {
        if (_hideMotion || width < 6) return;
        if (clip.Pointer is { } style)
        {
            var merged = EditorMedia.RunAt(Edit, offset);
            var plan = _assets[clip.SourceId].Pointer?.For(merged) ?? new FollowTrack([], merged.Start, merged.Length, style);
            long local = clip.Start - merged.Start;
            int visible = 0;
            foreach (var shot in plan.Shots)
            {
                if (shot.Begin >= local + clip.Length || visible > 100) break;
                if (shot.End <= local) continue;
                long first = Math.Max(shot.Begin, local), last = Math.Min(shot.End, local + clip.Length);
                double start = left + width * (first - local) / clip.Length;
                double w = Math.Max(1, width * (last - first) / clip.Length - 1);
                if (start > _scroll.HorizontalOffset + _scroll.ViewportWidth + 350 || start + w < _scroll.HorizontalOffset - 350) continue;
                var box = Tile(_tab == Inspector.Pointer ? Tint : Well, 5); box.Width = w; box.Height = 24; box.IsHitTestVisible = false;
                var content = Matrix([Math.Min(w, 52), -1]); box.Child = content;
                uint tint = shot.Disabled ? Sub : Blue;
                if (w > 43) Put(content, Copy(shot.Disabled ? "  关闭" : $"  {shot.Percent / 100d:0.##}×", 10.6, tint, 620));
                if (w > 85 && !shot.Disabled)
                {
                    var stroke = Put(content, new Polyline
                    {
                        Stroke = ColorOf(tint),
                        StrokeThickness = 1.1,
                        Opacity = .85,
                        HorizontalAlignment = HorizontalAlignment.Left,
                        VerticalAlignment = VerticalAlignment.Center,
                        Height = 16,
                        IsHitTestVisible = false
                    }, 1);
                    int count = (int)Math.Clamp(Math.Ceiling(w / 7), 12, 90);
                    for (int i = 0; i <= count; i++)
                    {
                        double u = (double)i / count;
                        double level = (plan.ScaleAt(first + (long)((last - first - 1) * u)) - 1) / (shot.Percent / 100d - 1);
                        stroke.Points.Add(new Windows.Foundation.Point((w - 59) * u, 13 - 9 * level));
                    }
                }
                Pin(_timeline, box, start, 132); visible++;
            }
            return;
        }
        if (!_clicks.TryGetValue(clip.SourceId, out var points)) return;
        var list = MotionPlan.Build(points, clip.Start, clip.Length, 30);
        if (list.Count == 0) return;
        double frames = clip.Length / 3000d;
        foreach (var item in list.Take(120))
        {
            double x = left + width * item.Begin / frames;
            double w = Math.Max(2, width * (item.End - item.Begin) / frames);
            var bar = Tile(Well, 5); bar.Height = 19; bar.Width = w;
            if (w >= 49) bar.Child = Copy("  · 点击", 10, Sub);
            Pin(_timeline, bar, x, 132);
        }
    }

    private void DrawLayerLanes(EditSnapshot edit, double low, double high)
    {
        if (!_attachLanes || _hideOverlay) return;
        foreach (var track in edit.Layers)
        {
            if (track.Card != null && ShowMotionLane) continue;
            if (track.Start >= edit.Duration || X(track.Start) > high || X(track.Start + track.Length) < low) continue;
            var segment = Tile(track.AudioOnly ? 0x288879u : 0x8548CFu, 2);
            segment.IsHitTestVisible = false;
            segment.Width = Math.Max(2, X(Math.Min(track.Start + track.Length, edit.Duration)) - X(track.Start));
            bool hasSpace = _scroll.ActualHeight >= 180;
            segment.Height = hasSpace ? 15 : 4;
            if (hasSpace && segment.Width > 52)
            {
                var name = Copy(track.Card != null ? "  动效" : track.AudioOnly ? "  声音" : "  画中画", 9.5, White, 560);
                segment.Child = name;
            }
            double y = hasSpace ? 160 : (track.AudioOnly ? 157 : 128);
            Pin(_timeline, segment, X(track.Start), y);
        }
    }

    private LayerClip? PickLayer(double y, long at)
    {
        if (_hideOverlay || !_attachLanes) return null;
        bool more = _scroll.ActualHeight >= 180;
        if (more)
        {
            if (y is < 159 or > 179) return null;
            return Edit.Layers.LastOrDefault(l => l.Start <= at && l.Start + l.Length > at);
        }
        bool audio = y >= 155;
        if (!audio && y is < 126 or >= 133) return null;
        return Edit.Layers.LastOrDefault(l => l.AudioOnly == audio && l.Start <= at && l.Start + l.Length > at);
    }

    private readonly Dictionary<Guid, float[]> _peaks = [];
    private readonly HashSet<Guid> _buildingPeak = [];
    private readonly SemaphoreSlim _waveSlot = new(1);
    private void DrawWaveform(double left, EditClip clip, double width)
    {
        if (width < 10 || _hideMotion) return;
        var asset = _assets[clip.SourceId];
        var band = Pin(_timeline, Tile(asset.HasAudio ? 0xD9EFE9u : Well, 5), left, 132);
        band.Width = width; band.Height = 24;
        if (!asset.HasAudio) { if (width > 55) band.Child = Copy("  无音轨", 10.5, Sub); return; }
        if (!_peaks.TryGetValue(asset.Id, out var peaks))
        {
            if (_buildingPeak.Add(asset.Id)) _ = ReadWaveform(asset);
            if (width > 66) band.Child = Copy("  分析波形…", 10, Sub);
            return;
        }
        if (peaks.Length == 0) return;
        var line = new Polyline { Stroke = ColorOf(0x31957B), StrokeThickness = 1.35, IsHitTestVisible = false };
        int count = (int)Math.Clamp(width / 2.4, 2, 1500);
        for (int i = 0; i < count; i++)
        {
            double pos = clip.Start + clip.Length * (i + .5) / count;
            float amplitude = peaks[Math.Clamp((int)(peaks.Length * pos / asset.Duration), 0, peaks.Length - 1)];
            double x = i * width / count;
            double y = Math.Clamp(Math.Sqrt(amplitude) * clip.Volume * 11, .5, 10);
            line.Points.Add(new(x, 11 - y)); line.Points.Add(new(x, 11 + y));
        }
        band.Child = line;
    }

    private async Task ReadWaveform(VideoAsset asset)
    {
        try
        {
            await _waveSlot.WaitAsync(_thumbCancel.Token);
            try
            {
                var data = await SpeechReader.Peaks(asset.Path, _thumbCancel.Token);
                if (_closed || !_assets.ContainsKey(asset.Id)) return;
                _peaks[asset.Id] = data;
                if (_soundView && _scrubPointer == null) DrawTimeline();
            }
            finally { _waveSlot.Release(); }
        }
        catch (Exception) { _peaks[asset.Id] = []; }
        finally { _buildingPeak.Remove(asset.Id); }
    }
}

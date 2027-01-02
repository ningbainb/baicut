using System.Text.Json;
using BaiCut.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private readonly TextBlock _reviewLabel=Copy("",11.5,Blue,600);
    private Border? _reviewRange, _reviewPin;
    private (long First,long Last)? _reviewSpan;

    // Tool times belong to the private draft. A previous tool may already have
    // removed time, or repeated a clip. Keep the user's own transport stationary.
    private void ReviewToolPosition(EditSnapshot draft,string tool,JsonElement args)
    {
        if(_assistantStop==null || args.ValueKind!=JsonValueKind.Object) return;
        long low=long.MaxValue, high=-1;
        void Point(long tick)
        {
            tick=Math.Clamp(tick,0,draft.Duration-1);
            if(!ReferenceEquals(draft,Edit))
            {
                if(draft.Map.Resolve(tick) is not { } source) return;
                var candidates=Edit.Map.Occurrences(source.SourceId,source.Ticks).ToArray();
                if(candidates.Length==0)return;
                var same = candidates.FirstOrDefault(c=>c.CutId==source.CutId);
                tick=same.CutId!=Guid.Empty ? same.Ticks : candidates.MinBy(c=>Math.Abs(_position-c.Ticks)).Ticks;
            }
            low=Math.Min(low,tick); high=Math.Max(high,tick);
        }
        void Probe(JsonElement e)
        {
            if(e.ValueKind==JsonValueKind.Number && e.TryGetDouble(out var seconds) &&
               double.IsFinite(seconds) && seconds>=0 && seconds<=draft.Duration/90000d+.0001)
                Point((long)Math.Round(seconds*90000));
        }
        if(args.TryGetProperty("times",out var times) && times.ValueKind==JsonValueKind.Array)
            foreach(var t in times.EnumerateArray().Take(9)) Probe(t);
        if(args.TryGetProperty("time",out var time)) Probe(time);
        if(args.TryGetProperty("start",out var start)) Probe(start);
        if(args.TryGetProperty("end",out var end)) Probe(end);
        if(high<0 && tool is "timeline_inspect" or "canvas_snapshot" or "canvas_review") Point(_position);
        if(high<0 && tool is "audio_analyze_edits" or "audio_transcribe" or "audio_preview_cuts")
        { Point(0); Point(draft.Duration-1); }
        if(high<0) return;
        _reviewSpan=(low,high);
        _reviewLabel.Text=Ui("正在查看   ") + Stamp(low,true) + (high-low>900 ? "  –  " + Stamp(high,true) : "");
        _reviewLabel.Visibility=Visibility.Visible;
        DrawReviewSpan();
    }

    private void DrawReviewSpan()
    {
        if (_reviewPin!=null) _timeline.Children.Remove(_reviewPin);
        if (_reviewRange!=null) _timeline.Children.Remove(_reviewRange);
        _reviewRange=_reviewPin=null;
        if (!Ready || _reviewSpan is not { } span || _assistantStop==null) return;
        double x=X(span.First), width=Math.Max(1.5,X(span.Last)-x);
        _reviewRange=Pin(_timeline,new Border { Width=width, Height=Math.Max(12,_timeline.Height-23),
            Background=ColorOf(Blue,22), BorderBrush=ColorOf(Blue,182),BorderThickness=new Thickness(1.5,2,0,0),
            IsHitTestVisible=false },x,22);
        var badge=Tile(Blue,5);
        badge.Width=26; badge.Height=17; badge.IsHitTestVisible=false;
        var label=Copy("AI",10,White,680); label.HorizontalAlignment=HorizontalAlignment.Center;
        badge.Child=label;
        _reviewPin=Pin(_timeline,badge,Math.Clamp(x-13,0,Math.Max(0,_timeline.Width-26)),3);
    }

    private void EndReviewSpan()
    {
        _reviewSpan=null;
        _reviewLabel.Visibility=Visibility.Collapsed;
        DrawReviewSpan();
    }
}

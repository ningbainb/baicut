namespace BaiCut.Core;

// Original media time, independent of the number of timeline occurrences.
public readonly record struct PreviewPage(Guid Source,long Page);

// One working-area hint and one explicit target, protected by the owner's
// lock. A viewport may advance the normal plan but must never evict a page.
public struct PreviewFocus
{
    private PreviewPage? _seek,_hint;
    public readonly bool Pending=>_seek.HasValue || _hint.HasValue;
    public void Seek(PreviewPage key){_seek=key;_hint=null;}
    public void Hint(PreviewPage? key)=>_hint=key==_seek?null:key;
    public bool Take(out PreviewPage key,out bool urgent)
    {
        urgent=_seek.HasValue;
        if((_seek??_hint) is not { } focus){key=default;return false;}
        key=focus;
        if(urgent)_seek=null;else _hint=null;
        return true;
    }
}

public static class PreviewPages
{
    public const long Span = 2*90_000L;

    // Give every source a turn near the playhead, then process local
    // batches to amortize hardware reader setup. The budget is shared.
    public static IEnumerable<PreviewPage> Interleave(IReadOnlyList<IReadOnlyList<PreviewPage>> plans,int maximum)
    {
        if(maximum<=0)yield break;
        HashSet<PreviewPage> seen=[];
        for(int from=0,batch=1;plans.Any(p=>p.Count>from);from+=batch,batch=8)
            foreach(var plan in plans)
                for(int i=from;i<Math.Min(plan.Count,from+batch);i++)
                    if(seen.Add(plan[i]))
                    {
                        yield return plan[i];
                        if(seen.Count==maximum)yield break;
                    }
    }

    // Draw only completed source pages, projected back onto each occurrence.
    // A trim, split or reorder never changes the underlying cache keys.
    public static IReadOnlyList<TimeSpan90> Covered(IEnumerable<Cut> clips, IReadOnlyCollection<PreviewPage> ready)
    {
        if(ready.Count==0)return [];
        var bySource=ready.GroupBy(p=>p.Source).ToDictionary(g=>g.Key,g=>g.Select(p=>p.Page).Order().ToArray());
        var spans=new List<TimeSpan90>();
        long at=0;
        foreach(var cut in clips)
        {
            if(bySource.TryGetValue(cut.SourceId,out var pages))
            {
                long first=cut.Start/Span,last=(cut.Start+cut.Length-1)/Span;
                int pos=Array.BinarySearch(pages,first);
                for(int i=pos<0?~pos:pos;i<pages.Length && pages[i]<=last;i++)
                {
                    long start=at+Math.Max(0,pages[i]*Span-cut.Start);
                    long end=at+Math.Min(cut.Length,pages[i]*Span-cut.Start+Span);
                    if(spans.Count>0 && spans[^1].End==start)spans[^1]=new(spans[^1].Start,end);
                    else spans.Add(new(start,end));
                }
            }
            at+=cut.Length;
        }
        return spans;
    }

    // Prioritize the working area and discontinuities, then fill in locality
    // order. Bound both the result and the work for repeated recordings.
    public static IReadOnlyList<PreviewPage> Plan(IEnumerable<Cut> clips,long cursor,int maximum)
    {
        if(maximum<=0)return [];
        var runs=new List<Cut>();
        long output=0;
        PreviewPage? focus=null;
        foreach(var clip in clips)
        {
            if(clip.Length<=0 || clip.Start<0 || clip.Start>long.MaxValue-clip.Length)continue;
            if(cursor>=output && cursor-output<clip.Length)
                focus=new(clip.SourceId,(clip.Start+(cursor-output))/Span);
            if(runs.Count>0 && runs[^1].SourceId==clip.SourceId && runs[^1].Start+runs[^1].Length==clip.Start)
                runs[^1]=runs[^1] with {Length=runs[^1].Length+clip.Length};
            else runs.Add(clip);
            output=checked(output+clip.Length);
        }
        var result=new List<PreviewPage>();
        HashSet<PreviewPage> seen=[];
        void Add(PreviewPage key)
        {
            if(result.Count<maximum && seen.Add(key))result.Add(key);
        }
        if(focus is { } first)Add(first);
        foreach(var run in runs)
        {
            // A user often reviews both trim boundaries before making
            // the first cut. Merge adjacent splits before scheduling them.
            Add(new(run.SourceId,run.Start/Span));
            Add(new(run.SourceId,(run.Start+run.Length-1)/Span));
            if(result.Count>=maximum)return result;
        }
        if(focus is { } current)
        {
            foreach(var run in runs.Where(x=>x.SourceId==current.Source))
            {
                long min=run.Start/Span, max=(run.Start+run.Length-1)/Span;
                if(current.Page<min || current.Page>max)continue;
                if(current.Page<max)Add(current with {Page=current.Page+1});
                if(current.Page>min)Add(current with {Page=current.Page-1});
                // A predictive chain may cover the neighboring two-second
                // page too. Reach the next playable section before the midpoint.
                if(current.Page+2<=max)Add(current with {Page=current.Page+2});
                if(current.Page-2>=min)Add(current with {Page=current.Page-2});
                break;
            }
        }
        // Give long spans a useful interior landing point, then fill
        // contiguously. Never schedule past a trimmed source interval.
        foreach(var run in runs)
        {
            if(run.Length>=8*Span)Add(new(run.SourceId,(run.Start+run.Length/2)/Span));
            if(result.Count>=maximum)return result;
        }
        foreach(var group in runs.GroupBy(r=>r.SourceId))
        {
            long next=0;
            foreach(var run in group.OrderBy(c=>c.Start))
            {
                long last=(run.Start+run.Length-1)/Span;
                for(long p=Math.Max(run.Start/Span,next);p<=last;p++)
                {
                    Add(new(run.SourceId,p));
                    if(result.Count>=maximum)return result;
                }
                next=Math.Max(next,last+1);
            }
        }
        return result;
    }
}

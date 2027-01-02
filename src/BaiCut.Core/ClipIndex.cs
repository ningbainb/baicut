namespace BaiCut.Core;

/// <summary>Search view of one immutable cut. It never owns a player or an editable sequence.</summary>
public sealed class ClipIndex
{
    public readonly record struct Section(StoryShot Shot,string Title,string Note,long Position);
    private readonly EditSnapshot _edit;
    private readonly IReadOnlyDictionary<Guid,(string File,string Title)> _names;
    public Section[] Sections {get;}
    private ClipIndex(EditSnapshot edit,Section[] sections,IReadOnlyDictionary<Guid,(string File,string Title)> names)
        =>(_edit,Sections,_names)=(edit,sections,names);

    public static ClipIndex Build(EditSnapshot edit,Func<Guid,string> source,Func<Guid,(string Name,string Note)> note,Func<Guid,string>? alias=null)
    {
        var shots=StoryShot.Read(edit);
        var names=new Dictionary<Guid,(string File,string Title)>();
        var rows=new Section[shots.Length];
        for(int i=0;i<shots.Length;i++)
        {
            var shot=shots[i];
            var (name,memo)=note(shot.Id);
            int cue=edit.Dialogue.Next(shot.Start);
            if(string.IsNullOrWhiteSpace(name)&&cue<edit.Dialogue.Cues.Count&&edit.Dialogue.Cues[cue].Start<shot.End)
                name=edit.Dialogue.Cues[cue].Text;
            for(int c=shot.First;c<shot.Next;c++)
            {
                var clip=edit.Clips[c];
                if(!names.ContainsKey(clip.SourceId))names.Add(clip.SourceId,(source(clip.SourceId),alias?.Invoke(clip.SourceId)??""));
                if(string.IsNullOrWhiteSpace(name)&&clip.Caption is {} caption)name=caption.Value;
            }
            if(string.IsNullOrWhiteSpace(name))
            {
                var file=names[edit.Clips[shot.First].SourceId];
                name=string.IsNullOrWhiteSpace(file.Title)?file.File:file.Title;
            }
            rows[i]=new(shot,name,memo,shot.Start);
        }
        return new(edit,rows,names);
    }

    public int SectionAt(long position)
    {
        int a=0,b=Sections.Length;
        while(a<b)
        {
            int mid=(a+b)/2;
            if(Sections[mid].Shot.End<=position)a=mid+1;else b=mid;
        }
        return Math.Min(a,Sections.Length-1);
    }

    public IEnumerable<Section> Search(string filter)
    {
        string term=filter.Trim();
        if(term.Length==0)return Sections;
        return Matches(term);
    }

    private IEnumerable<Section> Matches(string term)
    {
        bool Hit(string? s)=>s?.Contains(term,StringComparison.OrdinalIgnoreCase)==true;
        // Index matching source marks once. Repeating a clip thousands of times
        // must not allocate a marks × occurrences table.
        var marks=_edit.Markers.Items.Where(m=>Hit(m.Name)).GroupBy(m=>m.SourceId)
            .ToDictionary(g=>g.Key,g=>g.OrderBy(m=>m.Ticks).ToArray());
        var cues=_edit.Dialogue.Cues;
        foreach(var row in Sections)
        {
            var shot=row.Shot;
            bool found=false;
            for(int i=_edit.Dialogue.Next(shot.Start);i<cues.Count&&cues[i].Start<shot.End;i++)
            {
                var cue=cues[i];
                if(!Hit(cue.Text)&&!Hit(cue.Secondary))continue;
                found=true;
                yield return row with{Title=Hit(cue.Text)?cue.Text:cue.Secondary,Position=Math.Max(cue.Start,shot.Start)};
            }
            for(int i=shot.First;i<shot.Next;i++)
            {
                var clip=_edit.Clips[i];
                if(marks.TryGetValue(clip.SourceId,out var list))
                {
                    int a=0,b=list.Length;
                    while(a<b){int mid=(a+b)/2;if(list[mid].Ticks<clip.Start)a=mid+1;else b=mid;}
                    for(;a<list.Length&&list[a].Ticks<clip.Start+clip.Length;a++)
                    {
                        found=true;
                        yield return row with{Title=list[a].Name!,Position=_edit.At(i)+(list[a].Ticks-clip.Start)};
                    }
                }
                if(clip.Caption is {} cap&&Hit(cap.Value))
                {
                    found=true;
                    yield return row with{Title=cap.Value,Position=_edit.At(i)};
                }
            }
            if(found)continue;
            if(Hit(row.Title)||Hit(row.Note)){yield return row;continue;}
            for(int i=shot.First;i<shot.Next;i++)
            {
                var file=_names[_edit.Clips[i].SourceId];
                if(!Hit(file.File)&&!Hit(file.Title))continue;
                yield return row with{Position=_edit.At(i)};
                break;
            }
        }
    }
}

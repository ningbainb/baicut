namespace BaiCut.Core;

// Group membership is metadata only. Moving or forgetting an entry must
// never move or remove the original project or its media.
public enum ProjectOrder { Opened, Modified, Title, Duration }
public sealed record ProjectGroup(Guid Id,string Name,int Tint,int Badge);
public sealed record ProjectEntry(string Key,string Title,string? Poster,long Opened,long Modified,
    long Duration,int ClipCount,byte[] Trace,bool Star=false,Guid? Group=null);

public sealed class ProjectIndex
{
    private static readonly StringComparer Names=StringComparer.OrdinalIgnoreCase;
    public List<ProjectEntry> Entries { get; init; } = [];
    public List<ProjectGroup> Groups { get; init; } = [];
    public bool Rows { get; set; }
    public ProjectOrder Order { get; set; }

    public void Remember(ProjectEntry updated)
    {
        var i=Entries.FindIndex(x=>Names.Equals(x.Key,updated.Key));
        if (i<0) { Entries.Add(updated); return; }
        var old=Entries[i];
        Entries[i]=updated with {Star=old.Star,Group=old.Group};
    }

    public void PutGroup(ProjectGroup item)
    {
        item=item with { Name=item.Name.Trim() };
        if(item.Id==Guid.Empty || item.Name.Length is 0 or >60 || item.Tint is <0 or >7 || item.Badge is <0 or >7)
            throw new InvalidDataException("请填写文件夹名称。");
        if(Groups.Any(g=>g.Id!=item.Id && Names.Equals(g.Name,item.Name)))
            throw new InvalidDataException("项目库里已有同名文件夹。");
        int index=Groups.FindIndex(g=>g.Id==item.Id);
        if(index<0) Groups.Add(item);
        else Groups[index]=item;
    }

    public void RemoveGroup(Guid id)
    {
        Groups.RemoveAll(x=>x.Id==id);
        for(int i=0;i<Entries.Count;i++) if(Entries[i].Group==id) Entries[i]=Entries[i] with { Group=null };
    }

    private void Change(IEnumerable<string> keys,Func<ProjectEntry,ProjectEntry> update)
    {
        var set=keys.ToHashSet(Names);
        for(int i=0;i<Entries.Count;i++) if(set.Contains(Entries[i].Key)) Entries[i]=update(Entries[i]);
    }

    public void File(IEnumerable<string> keys,Guid? id)
    {
        if(id.HasValue && Groups.All(g=>g.Id!=id)) throw new InvalidDataException("此文件夹已移除。");
        Change(keys,x=>x with { Group=id });
    }
    public void Favorite(IEnumerable<string> keys,bool value) => Change(keys,x=>x with {Star=value});
    public void Forget(IEnumerable<string> keys)
    {
        var remove=keys.ToHashSet(Names);
        Entries.RemoveAll(x=>remove.Contains(x.Key));
    }

    public IEnumerable<ProjectEntry> Query(string search,Guid? group,bool stars,ProjectOrder order)
    {
        search=search.Trim();
        var matches=Entries.Where(x=>(group==null || x.Group==group) && (!stars || x.Star) &&
            (search.Length==0 || x.Title.Contains(search,StringComparison.OrdinalIgnoreCase)));
        var sorted=order switch
        {
            ProjectOrder.Title=>matches.OrderBy(x=>x.Title,StringComparer.CurrentCultureIgnoreCase),
            ProjectOrder.Duration=>matches.OrderByDescending(x=>x.Duration),
            ProjectOrder.Modified=>matches.OrderByDescending(x=>x.Modified),
            _=>matches.OrderByDescending(x=>x.Opened)
        };
        return sorted.ThenBy(x=>x.Title,StringComparer.CurrentCultureIgnoreCase);
    }
}

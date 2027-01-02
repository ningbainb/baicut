using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using BaiCut.Core;
using BaiCut.Media.Windows;

namespace BaiCut.Desktop;

internal enum BoardKind { Video, Photo, Audio, Recording, Generated }
internal sealed record BoardMedia(string Key,string Title,BoardKind Kind,long Duration,DateTimeOffset Time,string Group="")
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public bool Favorite {get;init;}
    [JsonIgnore] public string Path=>AppStorage.RestorePath(Key);
    internal static BoardMedia Take(RecordedClip clip,DateTimeOffset start)=>new(AppStorage.StorePath(clip.Path),
        System.IO.Path.GetFileNameWithoutExtension(clip.Path),BoardKind.Recording,EditSession.Ticks(clip.Duration),start);
}
internal sealed record BoardVersion(string Key,string Group,string Name);
internal sealed class BoardIndex
{
    public int Schema {get;init;}=1;
    public List<BoardMedia> Media {get;init;}=[];
    public List<BoardVersion> Versions {get;init;}=[];
    public string Group(string key)=>Versions.Find(v=>BoardStore.Same(v.Key,key))?.Group??key;
    public void Add(string project,BoardMedia item)
    {
        string group=Group(project);
        int match=Media.FindIndex(m=>BoardStore.Same(m.Group,group)&&BoardStore.Same(m.Key,item.Key));
        if(match<0)Media.Add(item with{Group=group});
        else if(item.Kind==BoardKind.Recording||Media[match].Duration==0)
            Media[match]=item with{Group=group,Favorite=item.Favorite||Media[match].Favorite,
                Title=Media[match].Title==Path.GetFileNameWithoutExtension(item.Path)?item.Title:Media[match].Title};
    }
    public void Move(BoardMedia item,string destination)
    {
        var found=Media.Find(m=>BoardStore.Same(m.Group,item.Group)&&BoardStore.Same(m.Key,item.Key))
            ??throw new IOException(Ui("这份素材已在其他窗口移动。"));
        Media.Remove(found);
        Add(destination,found);
    }
}

internal sealed record BoardPart(BoardMedia Media,long In,long Out,bool Sound=true,bool Camera=true,bool Pointer=true,bool Mic=true);
internal sealed record BoardNode(Guid Id,double X,double Y,double Width,BoardPart? Part,string Text);
internal sealed record ShotNote(string Name,string Note,BoardPart[] Alternatives);
internal sealed record BoardPage(int Schema,long Revision,BoardView View,BoardNode[] Nodes,Dictionary<Guid,ShotNote> Notes)
{
    public static BoardPage Empty=>new(1,0,new(0,0,1),[],[]);
}

// The inbox is shared by independent recorder and editor processes. Placement,
// shot notes and auditions are private to a version. Never copy media on save.
internal sealed class BoardConflict():IOException(Ui("另一窗口已更新创作板。请先另存副本，避免覆盖。"));

internal static class BoardStore
{
    public const string Launch="BAICUT_RECORD_DESTINATION",Open="BAICUT_OPEN_BOARD";
    public static string Home=>Path.Combine(AppStorage.Home,"Boards");
    public static string Shelf=>Path.Combine(Home,"index.json");
    private const int Limit=16*1024*1024;
    private static string Book(string key)=>Path.Combine(Home,Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key.ToUpperInvariant())))+".json");
    public static bool Same(string? a,string? b)=>string.Equals(a,b,StringComparison.OrdinalIgnoreCase);
    public static bool Local(string key)
    {
        if(string.IsNullOrWhiteSpace(key)||key.Length>4096)return false;
        string path=AppStorage.RestorePath(key);
        return Path.IsPathFullyQualified(path)&&!path.StartsWith(@"\\")&&!path.StartsWith("//")&&!path.Contains('\0')&&!path.AsSpan(2).Contains(':');
    }
    public static bool Project(string key)=>Local(key)&&key.EndsWith(".json",StringComparison.OrdinalIgnoreCase)&&File.Exists(AppStorage.RestorePath(key));

    internal static T Read<T>(string path,T initial)
    {
        var info=new FileInfo(path);
        if(!info.Exists)return initial;
        if(info.Length>Limit||info.Attributes.HasFlag(FileAttributes.ReparsePoint))throw new InvalidDataException(Ui("创作板索引过大或路径异常。"));
        using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
        return JsonSerializer.Deserialize<T>(file,JsonSerializerOptions.Web)??throw new InvalidDataException(Ui("无法打开创作板索引。"));
    }
    private static bool Valid(BoardMedia m)=>m!=null&&Local(m.Key)&&m.Title is {Length:>0 and <=512}&&m.Group!=null&&Enum.IsDefined(m.Kind)&&m.Duration>=0;
    public static BoardIndex Library()
    {
        var db=Read(Shelf,new BoardIndex());
        if(db is not {Schema:1,Media.Count:<=50000,Versions.Count:<=10000}||db.Media.Any(m=>!Valid(m))||
            db.Versions.Any(v=>v==null||!Local(v.Key)||!Local(v.Group)||v.Name is not {Length:>0 and <=90}))
            throw new InvalidDataException(Ui("素材索引版本不兼容或已损坏，原文件未修改。"));
        return db;
    }
    private static bool Valid(BoardPart p)=>p!=null&&Valid(p.Media)&&p.In>=0&&p.Out>p.In&&p.Out<=p.Media.Duration;
    private static bool Coordinate(double v)=>double.IsFinite(v)&&Math.Abs(v)<1e9;
    public static BoardPage Load(string key)
    {
        var page=Read(Book(key),BoardPage.Empty);
        if(page is not {Schema:1,Revision:>=0,Nodes.Length:<=5000,Notes.Count:<=10000}||
            !Coordinate(page.View.X)||!Coordinate(page.View.Y)||page.View.Zoom is <BoardView.Min or >BoardView.Max||
            page.Nodes.Any(n=>n==null||n.Id==Guid.Empty||!Coordinate(n.X)||!Coordinate(n.Y)||n.Width is <96 or >1200||
                n.Text is not {Length:<=4096}||n.Part!=null&&!Valid(n.Part))||page.Nodes.Select(n=>n.Id).Distinct().Count()!=page.Nodes.Length||
            page.Notes.Values.Any(n=>n==null||n.Name is not {Length:<=128}||n.Note is not {Length:<=4096}||
                n.Alternatives is not {Length:<=40}||n.Alternatives.Any(p=>!Valid(p))))
            throw new InvalidDataException(Ui("创作板数据不兼容，保留原文件。"));
        return page;
    }

    private static FileStream Lock(string path)
    {
        Directory.CreateDirectory(Home);
        for(int i=0;;i++)
        {
            try{return new FileStream(path+".lock",FileMode.OpenOrCreate,FileAccess.Write,FileShare.None);}
            catch(IOException)when(i<15){Thread.Sleep(12);}
        }
    }
    internal static void Commit<T>(string path,T value)
    {
        byte[] data=JsonSerializer.SerializeToUtf8Bytes(value,JsonSerializerOptions.Web);
        if(data.Length>Limit)throw new IOException(Ui("创作板索引超过 16 MB，请拆分项目。"));
        var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){f.Write(data);f.Flush(true);}
            File.Move(temp,path,true);
        }
        finally{if(File.Exists(temp))File.Delete(temp);}
    }
    public static BoardIndex Change(Action<BoardIndex> mutate)
    {
        using var gate=Lock(Shelf);
        var db=Library();mutate(db);
        if(db.Media.Count>50000||db.Versions.Count>10000||db.Media.Any(m=>!Valid(m)))throw new InvalidDataException(Ui("素材过多或路径无效，请检查原片。"));
        Commit(Shelf,db);
        return db;
    }
    public static void Save(string key,BoardPage page,long expected)
    {
        string path=Book(key);
        using var gate=Lock(path);
        if(Load(key).Revision!=expected)throw new BoardConflict();
        Commit(path,page);
    }
}

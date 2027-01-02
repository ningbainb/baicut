namespace BaiCut.Media.Windows;

// Reversible discard works on removable volumes and network destinations too.
// No recursive move, filename scan or delete. Only publish this run's own files.
public static class TakeArchive
{
    public static string Folder(string root)=>Path.Combine(Path.GetFullPath(root),"BaiCut 回收站");

    public static string Reserve(string root)
    {
        var bin=Directory.CreateDirectory(Folder(root));
        if(bin.Attributes.HasFlag(FileAttributes.ReparsePoint))throw new IOException("回收站位置不可用。");
        string key=$"{DateTime.Now:yyyy-MM-dd HH-mm-ss} · {Guid.NewGuid():N}"[..30];
        var path=Path.Combine(bin.FullName,key);
        if(Directory.Exists(path) || File.Exists(path))throw new IOException("当前录制的回收目录已存在。");
        if(Directory.CreateDirectory(path).Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("无法使用录制回收目录。");
        return path;
    }

    public static string NameCamera(string recorded,string requested)
    {
        string name=BaiCut.Core.TakeTitle.Clean(requested);
        if(name.Length==0)return recorded;
        for(int i=0;i<10000;i++)
        {
            string leaf=i==0?name:$"{name} ({i})";
            string path=Path.Combine(Path.GetDirectoryName(recorded)!,leaf+Path.GetExtension(recorded));
            if(Occupied(path))continue;
            try {File.Move(recorded,path,false);return path;}
            catch(IOException) when(File.Exists(path)){ }
        }
        return recorded;
    }

    public static string ArchiveCamera(string recorded)
    {
        string target=Path.Combine(Reserve(Path.GetDirectoryName(recorded)!),Path.GetFileName(recorded));
        File.Move(recorded,target,false);
        return target;
    }

    // Avoid attaching a leftover pointer, audio or camera file to a new take
    // after a user moved an older MP4 out of the output folder.
    private static readonly string[] Companions=[".mic.m4a",".system.m4a",".camera.mp4",".camera.mov",".camera.json",
        ".cursor.json",".focus.json",".keys.json",".markers.txt",".baicut.json"];
    internal static bool Occupied(string video)=>File.Exists(Path.ChangeExtension(video,".mov"))||File.Exists(Path.ChangeExtension(video,".mp4"))||File.Exists(video) || Directory.Exists(video) ||
        Companions.Any(extension=>File.Exists(Path.ChangeExtension(video,extension)));
}

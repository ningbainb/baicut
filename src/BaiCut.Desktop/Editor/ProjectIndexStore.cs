using System.Text.Json;
using BaiCut.Core;
using BaiCut.Media.Windows;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private static string ProjectListPath => Path.Combine(ProjectHome,"projects.json");
    private static readonly JsonSerializerOptions CatalogJson = new(JsonSerializerDefaults.Web);

    private static ProjectIndex ReadIndex()
    {
        if (Program.EditorCheck!=null) return new();
        var info=new FileInfo(ProjectListPath);
        if (!info.Exists)
        {
            // Only seed the one path explicitly remembered by earlier versions.
            var first=new ProjectIndex();
            if (File.Exists(RecentPath))
            {
                var key=File.ReadAllText(RecentPath).Trim();
                var path=AppStorage.RestorePath(key);
                if (Path.IsPathFullyQualified(path) && !path.StartsWith(@"\\",StringComparison.Ordinal) && File.Exists(path))
                {
                    var stamp=File.GetLastWriteTimeUtc(path).Ticks;
                    first.Remember(new(key,Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(path)),
                        null,stamp,stamp,0,0,[]));
                }
            }
            return first;
        }
        if (info.Length>16*1024*1024) throw new InvalidDataException(Ui("项目库索引过大。"));
        var index=JsonSerializer.Deserialize<ProjectIndex>(File.ReadAllBytes(info.FullName),CatalogJson);
        if (index?.Entries==null || index.Groups==null || !Enum.IsDefined(index.Order) ||
            index.Groups.Any(g=>g==null || g.Name==null || g.Tint is <0 or >7 || g.Badge is <0 or >7) ||
            index.Entries.Any(e=>e==null || string.IsNullOrWhiteSpace(e.Key) || e.Title==null || e.Trace==null ||
                e.Modified<0 || e.Modified>DateTime.MaxValue.Ticks || e.Opened<0 || e.Opened>DateTime.MaxValue.Ticks || e.Duration<0))
            throw new InvalidDataException(Ui("项目库索引无效，请从文件菜单打开原工程。"));
        return index;
    }

    // Serialize modifications across independent editor windows. No directories
    // are scanned on startup. Corrupt or locked catalogs never replace user data.
    private static ProjectIndex WriteIndex(Action<ProjectIndex> edit)
    {
        Directory.CreateDirectory(ProjectHome);
        using var gate=new FileStream(ProjectListPath+".lock",FileMode.OpenOrCreate,FileAccess.Write,FileShare.None,
            1,FileOptions.None);
        var index=ReadIndex();
        edit(index);
        var temp=ProjectListPath+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            var bytes=JsonSerializer.SerializeToUtf8Bytes(index,CatalogJson);
            if(bytes.Length>16*1024*1024)throw new InvalidDataException(Ui("项目库索引过大。"));
            using (var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)) file.Write(bytes);
            File.Move(temp, ProjectListPath, true);
        }
        finally { if(File.Exists(temp)) File.Delete(temp); }
        return index;
    }

    private ProjectEntry DescribeLibraryEntry(string path)
    {
        const int count=64;
        var trace = new byte[count];
        var edit=Edit;
        void Mark(long start,long end,int channel)
        {
            int lo=(int)Math.Clamp(start*(double)count/edit.Duration,0,count-1);
            int hi=(int)Math.Clamp(Math.Ceiling(end*(double)count/edit.Duration),lo+1,count);
            for(int n=lo;n<hi;n++) trace[n]|=(byte)channel;
        }
        for (int i=0;i<edit.Clips.Count;i++)
        {
            var clip=edit.Clips[i];
            Mark(edit.At(i),edit.At(i)+clip.Length,(i%2==0 ? 1:2) | (clip.Pointer!=null || clip.Spatial!=null || clip.Regions!=null ? 4:0));
        }
        foreach(var cue in edit.Dialogue.Cues) Mark(cue.Start,cue.End,8);
        foreach(var layer in edit.Layers) Mark(layer.Start,layer.Start+layer.Length,layer.AudioOnly ? 16:32);
        var poster=_assets[edit.Clips[edit.Find(_position)].SourceId].Path;
        bool masked=edit.Clips.Any(c=>c.HasMask);
        return new(AppStorage.StorePath(path),_name,masked ? null : AppStorage.StorePath(poster),
            DateTime.UtcNow.Ticks,File.GetLastWriteTimeUtc(path).Ticks,edit.Duration,edit.Clips.Count,trace);
    }

    private void RememberProject(string path)
    {
        if(Program.EditorCheck!=null || _session==null)return;
        try
        {
            var entry=DescribeLibraryEntry(path);
            var group=_selectedCatalogFolder;
            WriteIndex(index=>
            {
                if(group!=null && index.Groups.Any(g=>g.Id==group)) entry=entry with { Group=group };
                index.Remember(entry);
            });
        }
        catch (Exception ex) { Notify(Ui("工程已保留，项目库更新失败。")+ex.Message); }
    }
}

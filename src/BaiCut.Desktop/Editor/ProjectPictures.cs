using System.Globalization;
using System.Text.Json;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    // A project remains a single portable document. Only the on-disk snapshot
    // uses @indices, never the undo history or an exported title package.
    private const int MaxManifestBytes=32*1024*1024;
    private const int MaxPictures=2048;

    private static async Task<ProjectFile> ReadManifest(string path)
    {
        await using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,
            FileOptions.Asynchronous|FileOptions.SequentialScan);
        if(input.Length is <2 or >MaxManifestBytes)throw new InvalidDataException(Ui("无法读取此工程。"));
        var file=await JsonSerializer.DeserializeAsync<ProjectFile>(input,JsonSerializerOptions.Web).ConfigureAwait(false);
        if(file==null||file.Layers is {Length:>2048})throw new InvalidDataException(Ui("无效的工程文件。"));
        return LoadPictures(file);
    }

    private static ProjectFile RewritePictures(ProjectFile file,Func<string,string> map)
    {
        if(file.Layers==null)return file;
        LayerReference[]? changed=null;
        for(int i=0;i<file.Layers.Length;i++)
        {
            var item=file.Layers[i];
            if(item?.Layer==null)throw new InvalidDataException(Ui("空白的图层记录。"));
            if(item.Layer.Card is not {Art:{} art} card)continue;
            if(art.Layers is not {Count:>0 and <=32}||art.Layers.Any(n=>n==null))
                throw new InvalidDataException(Ui("标题图层无效。"));
            if(!art.Layers.Any(n=>n.Png!=null))continue;
            var nodes=art.Layers.Select(n=>n.Png is {} png?n with{Png=map(png)}:n).ToArray();
            var next=card with{Art=art with{Layers=nodes}};
            changed??=file.Layers.ToArray();
            changed[i]=item with{Layer=item.Layer with{Card=next}};
        }
        return changed==null?file:file with{Layers=changed};
    }

    private static ProjectFile StorePictures(ProjectFile file)
    {
        var ids=new Dictionary<string,string>(StringComparer.Ordinal);
        var refs=new Dictionary<string,string>(ReferenceEqualityComparer.Instance);
        var images=new List<string>();
        long size=0;
        string Intern(string png)
        {
            if(refs.TryGetValue(png,out var cached))return cached;
            if(!ids.TryGetValue(png,out var id))
            {
                if((size+=png.Length)>MaxManifestBytes||images.Count>=MaxPictures)throw new InvalidDataException(Ui("标题图片过多，请改用图片轨道。"));
                id="@"+images.Count.ToString(CultureInfo.InvariantCulture);
                images.Add(png);ids.Add(png,id);
            }
            return refs[png]=id;
        }
        var result=RewritePictures(file,Intern);
        return images.Count==0?result:result with{Schema=Math.Max(17,result.Schema),Pictures=images.ToArray()};
    }

    private static ProjectFile LoadPictures(ProjectFile file)
    {
        if(file.Pictures is not {} images)return file;
        if(file.Schema is not (17 or 18)||images.Length>MaxPictures)throw new InvalidDataException(Ui("工程图片表无效。"));
        string Resolve(string id)
        {
            if(id.Length is >=2 and <=5&&id[0]=='@'&&int.TryParse(id.AsSpan(1),NumberStyles.None,CultureInfo.InvariantCulture,out int i)
               &&(uint)i<images.Length&&images[i] is {Length:>0 and <=1398104} png)return png;
            throw new InvalidDataException(Ui("工程缺少标题图片。"));
        }
        return RewritePictures(file,Resolve) with{Pictures=null};
    }
}

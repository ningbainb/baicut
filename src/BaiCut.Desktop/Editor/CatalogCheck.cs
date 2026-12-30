#if BAICUT_DIAGNOSTICS
using BaiCut.Core;
using BaiCut.Media.Windows;
using System.Text.Json;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private async Task CheckCatalogAsync(string folder)
    {
        static async Task Until(Func<bool> ready,string message)
        {
            for(int i=0;i<150;i++) { if(ready())return; await Task.Delay(50); }
            throw new InvalidOperationException(message);
        }

        string[] titles=["屏幕 3D · 空间运镜","讲解视频 · 字幕校对","六种镜头质感","动效与标题","光标跟随"];
        var samples=Enumerable.Range(0,5).Select(i=>Path.Combine(folder,$"input-{i}.mp4")).ToArray();
        var index=new ProjectIndex();
        var first=new ProjectGroup(Guid.NewGuid(),"录屏教程",1,0);
        var second=new ProjectGroup(Guid.NewGuid(),"剪辑技巧",0,3);
        var third=new ProjectGroup(Guid.NewGuid(),"产品演示",2,2);
        foreach(var g in new[]{ first,second,third })index.PutGroup(g);
        for(int i=0;i<samples.Length;i++)
        {
            var files=i==0 ? samples.Take(2).ToArray() : new[]{samples[i]};
            var output=await CreateLibraryProject(titles[i],files,folder,null,CancellationToken.None);
            long stamp = DateTime.UtcNow.AddMinutes(-i*15).Ticks;
            var trace=Enumerable.Range(0,64).Select(x=>(byte)((x/12)%2 + 1 + (x%4==0 ? 0:8) + (x>38 ? 4:0))).ToArray();
            index.Remember(new(output.Manifest,titles[i],samples[i],stamp,stamp,output.Length,files.Length,trace,i==0||i==3,
                i%3==0?first.Id:i%3==1?second.Id:third.Id));
        }
        var manifest=Path.Combine(folder,"catalog.json");
        await File.WriteAllBytesAsync(manifest,JsonSerializer.SerializeToUtf8Bytes(index,CatalogJson));
        OpenCatalog(JsonSerializer.Deserialize<ProjectIndex>(await File.ReadAllBytesAsync(manifest),CatalogJson));
        await Task.Delay(1100);
        if(_catalogWindow==null)throw new InvalidOperationException("No catalog");
        await Inspection.SaveAsync(_root,folder,"library");
        Program.Trace("Local covers "+_posterImages.Count);
        Visit(LibraryPage.Starred);
        ChangeCatalog(i=>i.Rows=true);
        await Task.Delay(200);
        await Inspection.SaveAsync(_root,folder,"traces");
        Visit(LibraryPage.All);
        _catalogSearch!.Text="运镜";
        if(_catalog.Query(_catalogSearch.Text,null,false,ProjectOrder.Opened).Count()!=1)throw new InvalidOperationException("Catalog search");
        OpenLibraryEntry(index.Entries[0]);
        await Until(()=>Ready && !_opening && _catalogWindow==null && _thumbs.Count==2,"Open from catalog");
        if(Edit.Clips.Count!=2)throw new InvalidOperationException("Two clip project");
        long playhead=_position;
        var initial=Edit;
        long hover=Edit.At(1)+45000;
        QueueHoverFrame(hover);
        await Until(()=>_hoverFrame==hover,"Second source hover");
        if(_position!=playhead || !ReferenceEquals(Edit,initial)) throw new InvalidDataException("Hover changed playhead or draft");
        HideHover();
        if(DisplayTime!=playhead)throw new InvalidDataException("Hover restore");
        Seek(hover);
        await Until(()=>_seekPresenter?.Presented>=1,"Exact second source");
        Seek(45000);
        await Until(()=>_seekPresenter?.Presented>=2,"Exact first source");
        Program.Trace("Catalog projects, two-source hover, playhead restoration and exact returns passed.");
    }
}
#endif

using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml.Controls;

namespace BaiCut.Desktop;

internal sealed partial class RecorderWindow
{
    private string _archiveKey=TakeLaunchKey();
    private string? _archiveTitle;
    private static string TakeLaunchKey()
    {
        var value=Environment.GetEnvironmentVariable(BoardStore.Launch)??"";
        Environment.SetEnvironmentVariable(BoardStore.Launch,null);
        return value.Length<=4096?value:"";
    }
    private BoardMedia? _archived;
    private ProjectEntry[] _destinations=[];
    private bool _choosingDestination;

    private string DestinationName(string key)
    {
        if(key=="")return Ui("待整理");
        string name=_archiveTitle??Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(key));
        if(name=="打开工程")name=Path.GetFileName(Path.GetDirectoryName(key))?.Replace(" - BaiCut","")??name;
        int limit=UiText.English?14:8;
        return name.Length<=limit?name:name[..(limit-1)]+"…";
    }

    private async Task IndexTake(RecordedClip clip,DateTimeOffset start)
    {
        _archived=null;
        if(Program.Inspect!=null||clip.EndAction!=TakeEnd.Save)return;
        try
        {
            var key=_archiveKey;
            _archived=await Task.Run(()=>
            {
                var item=BoardMedia.Take(clip,start);
                var target=BoardStore.Project(key)?key:"";
                var db=BoardStore.Change(x=>x.Add(target,item));
                return item with{Group=db.Group(target)};
            });
            if(_archived.Group=="")_archiveKey="";
        }
        catch(Exception){/* Saving the file succeeds independently of the optional index. */}
    }

    private async void ChooseDestination()
    {
        if(_choosingDestination||_closing)return;
        _choosingDestination=true;
        try
        {
            _destinations=await Task.Run(EditorWindow.RecordingDestinations);
            if(_closing||Phase is not (RecorderPhase.Idle or RecorderPhase.Review))return;
            _sheet=Sheet.Archive;Render(false);
        }
        catch(Exception){Toast(Ui("项目列表暂时不可用，录屏仍会保存。"));}
        finally{_choosingDestination=false;}
    }

    private async void SetDestination(string? key,string? title=null)
    {
        if(_choosingDestination)return;
        _choosingDestination=true;
        var item=Phase==RecorderPhase.Review?_archived:null;
        try
        {
            if(key==null)key=await EditorWindow.QuickProject(title??"");
            if(key!=""&&!BoardStore.Project(key))throw new IOException(Ui("找不到目标项目。"));
            if(item!=null)
            {
                var db=await Task.Run(()=>BoardStore.Change(x=>x.Move(item,key)));
                _archived=item with{Group=db.Group(key)};
            }
            _archiveKey=key;
            _archiveTitle=_destinations.FirstOrDefault(p=>BoardStore.Same(p.Key,key))?.Title??
                (string.IsNullOrWhiteSpace(title)?null:title);
            if(!_closing){_sheet=Sheet.None;Render(false);}
        }
        catch(Exception e){if(!_closing){_sheet=Sheet.None;Toast(e.Message);}}
        finally{_choosingDestination=false;}
    }

    private Canvas ArchiveCard()
    {
        bool review=Phase==RecorderPhase.Review;
        var card=Row(review?358:312,140+(_destinations.Length+1)*37);
        TitleRow(card,review?Ui("更改素材归属"):Ui("下一段存到"),Dismiss);
        int top=52;
        void Option(string key,string title)
        {
            var face=TextSlot((BoardStore.Same(_archiveKey,key)?"✓   ":"     ")+title,card.Width-52,33,12.5,
                BoardStore.Same(_archiveKey,key)?Accent:TextInk);
            Place(card,Key(face,card.Width-32,34,title,()=>SetDestination(key)),16,top);top+=37;
        }
        Option("",Ui("待整理"));
        foreach(var p in _destinations)Option(p.Key,p.Title);
        var input=new TextBox{PlaceholderText=Ui("新项目名称"),MaxLength=70,Width=card.Width-117,Height=34,
            FontFamily=InterfaceStyle.TextFace,FontSize=12.5,CornerRadius=new(8)};
        Place(card,input,18,top+5);
        Place(card,Key(Label(Ui("新建"),12.5,Accent,600),72,34,Ui("新建并选中项目"),()=>SetDestination(null,input.Text.Trim()),Wash),card.Width-90,top+5);
        Place(card,TextSlot(Ui("只更改素材归属，原文件留在保存目录。"),card.Width-34,25,11,Secondary),18,top+45);
        return card;
    }
}

internal sealed partial class EditorWindow
{
    internal static ProjectEntry[] RecordingDestinations()=>ReadIndex().Entries.OrderByDescending(x=>x.Opened)
        .Where(x=>BoardStore.Project(x.Key)).Take(5).ToArray();

    internal static async Task<string> QuickProject(string name)
    {
        if(string.IsNullOrWhiteSpace(name))name=Ui("录制项目 ")+DateTime.Now.ToString("MMdd-HHmm");
        var target=await CreateBlankFile(name,Path.Combine(RecorderSettings.DefaultFolder(),Ui("项目")),new(1,30),CancellationToken.None);
        string key=AppStorage.StorePath(target);
        await Task.Run(()=>WriteIndex(i=>i.Remember(new(key,SafeName(name),null,DateTime.UtcNow.Ticks,
            File.GetLastWriteTimeUtc(target).Ticks,0,0,[]))));
        return key;
    }
}

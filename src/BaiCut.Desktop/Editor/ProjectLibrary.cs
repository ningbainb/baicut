using System.Diagnostics;
using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using WinKey = Windows.System.VirtualKey;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private enum LibraryPage { Home, All, Recent, Starred, Folder }
    private readonly HashSet<string> _catalogSelection = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,BitmapImage> _posterImages = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _coverSlots = new(2);
    private Grid? _catalogWindow;
    private StackPanel? _catalogRail, _catalogPage;
    private ScrollViewer? _catalogScroll;
    private TextBox? _catalogSearch;
    private ProjectIndex _catalog = new();
    private Guid? _selectedCatalogFolder;
    private LibraryPage _libraryPage;
    private string[]? _dragProjects;
    private int _catalogRevision,_catalogLimit=24,_libraryColumns;
    private static string[] OrderTitles => UiOptions<string[]>(static () => [Ui("最近打开"),Ui("最近修改"),Ui("名称"),Ui("时长")]);

    private void OpenCatalog(ProjectIndex? sample=null)
    {
        if (_closed || _dialog || _loading || _catalogWindow!=null || _take!=null || Working) return;
        if (_session!=null) { PausePlayback(); HideHover(); }
        try { _catalog=sample ?? ReadIndex(); }
        catch(Exception e) { Notify(Ui("无法读取项目库。")+e.Message); return; }
        ParkPreview(true);
        _libraryPage=LibraryPage.Home;
        _selectedCatalogFolder=null;
        var view=_catalogWindow=Matrix([188,-1],[56,-1]);
        view.Background=ColorOf(White);
        Put(_root,view);
        Grid.SetRowSpan(view,4);
        Canvas.SetZIndex(view,15); Canvas.SetZIndex(_toastBox,20);
        BuildLibraryHeader(view);
        var side=Put(view,new ScrollViewer { Background=ColorOf(Chrome),HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled },0,1);
        _catalogRail=Rail(3,true);
        _catalogRail.Margin=new Thickness(11,18,11,20);
        side.Content=_catalogRail;
        _catalogScroll=Put(view,new ScrollViewer { HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled },1,1);
        _catalogPage=Rail(16,true);
        _catalogPage.Margin=new Thickness(25,21,25,32);
        _catalogScroll.Content=_catalogPage;
        _catalogScroll.SizeChanged+=(_,e)=>
        {
            int next=Math.Max(1,(int)((e.NewSize.Width-31)/217));
            if(next!=_libraryColumns){_libraryColumns=next;DrawCatalog();}
        };
        RefreshCatalog();
    }

    private Grid? _libraryHeader;
    private void BuildLibraryHeader(Grid view)
    {
        string query=_catalogSearch?.Text??"";
        if(_libraryHeader!=null)view.Children.Remove(_libraryHeader);
        var bar=_libraryHeader=Put(view,Matrix([0,0,-1,0,0,0,0]));
        Grid.SetColumnSpan(bar,2);
        bar.Background=ColorOf(Chrome);
        bar.BorderBrush=ColorOf(Faint);
        bar.BorderThickness=new Thickness(0,0,0,1);
        bar.Padding=new Thickness(12,0,18,0);
        Put(bar,WindowLamps());
        var heading = Put(bar, Rail(7), 1);
        heading.Children.Add(_catalogIcon = BaiCutBrand.Logo(23));
        heading.Children.Add(Copy(Ui("项目库"),16,Text,650));
        heading.Children.Add(Word(Ui("创作板"),Ui("进入当前创作板或新建项目"),()=>_=OpenBoard(),64,height:30,fill:Raised));
        var handle=Put(bar,new Grid {Background=ColorOf(Chrome,0)},2);
        handle.PointerPressed+=(_,e)=>
        {
            if(!e.GetCurrentPoint(handle).Properties.IsLeftButtonPressed)return;
            e.Handled=true;
            long now=Environment.TickCount64;
            if(now-_lastDrag<320){_lastDrag=0;ToggleMax();return;}
            _lastDrag=now;ReleaseDrag();SystemMove(_hwnd,0x0112,0xF012,0);
        };
        Put(bar,Word(Ready ? Ui("返回剪辑") : Ui("进入剪辑台"),Ui("关闭项目库   Esc"),CloseCatalog,102,"\uE72B",height:31),3);
        var search=_catalogSearch=Put(bar,new TextBox
        {
            PlaceholderText=Ui("搜索项目"),Width=150,Height=31,MinHeight=29,FontSize=12.5,
            Margin=new Thickness(10,0,10,0),BorderThickness=new Thickness(0),Background=ColorOf(Paper),
            CornerRadius=new CornerRadius(9),Padding=new Thickness(10,4,6,4),VerticalAlignment=VerticalAlignment.Center
        },4);
        Put(bar,Word(Ui("打开项目"),Ui("打开视频或项目   Ctrl+O"),()=>_=ChooseFiles(false),105,"\uE8E5",height:31,fill:Paper),5);
        var create=Put(bar,Word(Ui("新建项目"),Ui("新建空项目或从素材开始   Ctrl+N"),()=>_=CreateBlank(),108,"\uE710",true,31),6);
        create.Margin=new Thickness(9,0,0,0);
        search.Text=query;
        search.TextChanged+=(_,_)=> { _catalogLimit=24; _catalogSelection.Clear(); DrawCatalog(); };
    }

    private void CloseCatalog()
    {
        if(_catalogWindow==null)return;
        _catalogRevision++;
        _root.Children.Remove(_catalogWindow);
        _catalogIcon=null;_libraryHeader=null;
        _catalogWindow=null; _catalogScroll=null; _catalogSearch=null;
        _catalogRail=null; _catalogPage=null;
        _posterImages.Clear(); _catalogSelection.Clear(); _dragProjects=null;
        _selectedCatalogFolder=null;
        _catalog=new();
        ParkPreview(AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter
            {State:Microsoft.UI.Windowing.OverlappedPresenterState.Minimized});
    }

    private void ChangeCatalog(Action<ProjectIndex> edit)
    {
        try
        {
            if(Program.EditorCheck!=null) edit(_catalog);
            else _catalog=WriteIndex(edit);
            if(_selectedCatalogFolder!=null && !_catalog.Groups.Any(g=>g.Id==_selectedCatalogFolder))
            {
                _selectedCatalogFolder=null; _libraryPage=LibraryPage.All;
            }
            _catalogSelection.Clear();
            RefreshCatalog();
        }
        catch(Exception e){Notify(e.Message);}
    }

    private void Visit(LibraryPage page,Guid? folder=null)
    {
        _libraryPage=page; _selectedCatalogFolder=folder;
        _catalogScroll?.ChangeView(null,0,null,true); _catalogLimit=24;_catalogSelection.Clear();
        if (_catalogSearch!=null) _catalogSearch.Text="";
        RefreshCatalog();
    }

    private void RefreshCatalog()
    {
        if (_catalogRail==null)return;
        _catalogRail.Children.Clear();
        void Link(string text,string glyph,Action run,string? hint=null,bool highlighted=false)
        {
            // A fixed icon column keeps short commands and translated labels on the same guides.
            var content=Matrix([18,-1]);
            content.Margin=new Thickness(10,0,5,0);
            content.ColumnSpacing=10;
            Put(content,Symbol(glyph,16,highlighted ? Blue:Sub)).HorizontalAlignment=HorizontalAlignment.Center;
            Put(content,Copy(text,13.5,highlighted ? Blue:Text,570),1);
            var key=ActionKey(content,hint??text,run,0,36,highlighted ? Tint:null,9);
            key.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            _catalogRail.Children.Add(key);
        }
        void Side(LibraryPage page,string text,string glyph)=>
            Link(text,glyph,()=>Visit(page),highlighted:_libraryPage==page);
        Side(LibraryPage.Home,Ui("项目库"),"\uE80F");
        Side(LibraryPage.All,Ui("全部项目"),"\uECA5");
        Side(LibraryPage.Recent,Ui("最近打开"),"\uE81C");
        Side(LibraryPage.Starred,Ui("已收藏"),"\uE734");
        var line=Line(); line.Margin=new Thickness(5,10,5,9);_catalogRail.Children.Add(line);
        var folders=Matrix([-1,0]);
        Put(folders,Copy(Ui("文件夹"),12,Sub,580)).Margin=new Thickness(10,0,0,0);
        Put(folders,Tool("\uE710",Ui("添加文件夹"),()=>_=EditCatalogGroup(),13,27),1);
        _catalogRail.Children.Add(folders);
        foreach(var group in _catalog.Groups) _catalogRail.Children.Add(GroupButton(group,true));
        var foot=Line(); foot.Margin=new Thickness(5,12,5,8);
        _catalogRail.Children.Add(foot);
        Link(LanguageLabel,"\uE774",SwitchLanguage,"English / 简体中文");
        bool update=AppUpdates.Available;
        Link(update ? Ui("发现新版本") : Ui("检查更新"),"\uE895",OpenUpdates,Ui("检查 BaiCut 更新"),update);
        Link(Ui("问题反馈"),"\uE939",OpenFeedback,Ui("反馈问题与查看处理进度"));
        Link(Ui("使用帮助"),"\uE897",ShowEditorHelp,Ui("使用帮助  F1"));
        Link(Ui("开始录制"),"\uE7C8",StartRecorder,Ui("打开录制条"));
        Link(Ui("导入手机视频"),"\uE8EA",()=>_=NewCatalogProject(true),Ui("复制所选视频，拔线后继续剪辑"));
        Link(Ui("导入 Mac 工程"),"\uE896",()=>_=PickDogProject(),Ui("从 DogSC 工程生成可编辑副本"));
        foreach(var backup in InterruptedEdits())
            Link(Ui("恢复  ")+backup.LastWriteTime.ToString("MM/dd HH:mm"),"\uE777",
                ()=>_=ImportMany([backup.FullName],false),Ui("另存未保存的剪辑"),highlighted:true);
        DrawCatalog();
    }

    private void DrawCatalog()
    {
        if (_catalogPage==null || _catalogScroll==null || _catalogSearch==null)return;
        int rev=++_catalogRevision;
        var content=_catalogPage;
        content.Children.Clear();
        var group=_catalog.Groups.FirstOrDefault(f=>f.Id==_selectedCatalogFolder);
        string query=_catalogSearch.Text.Trim();
        bool home=_libraryPage==LibraryPage.Home && query.Length==0;
        if (home)
        {
            var row=Matrix([-1,0]);
            Put(row,Copy(Ui("文件夹"),17,Text,640));
            Put(row,Word(Ui("新建文件夹"),Ui("给系列项目归类"),()=>_=EditCatalogGroup(),112,"\uE710",height:29,fill:Paper),1);
            content.Children.Add(row);
            if(_catalog.Groups.Count>0)
            {
                var shelf=Rail(12);
                foreach(var f in _catalog.Groups) shelf.Children.Add(GroupButton(f,false));
                content.Children.Add(new ScrollViewer { Content=shelf,HorizontalScrollMode=ScrollMode.Enabled,VerticalScrollMode=ScrollMode.Disabled,
                    HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,Height=164 });
            }
            else content.Children.Add(NewFolderTile());
        }
        var head=Matrix([-1,0,0,0,0]);
        string name=query.Length>0 ? Ui("搜索结果") : _libraryPage switch
        {
            LibraryPage.Folder=>group?.Name ?? Ui("文件夹"), LibraryPage.All=>Ui("全部项目"),
            LibraryPage.Starred=>Ui("已收藏"),_=>Ui("最近打开")
        };
        var order=(_libraryPage is LibraryPage.Home or LibraryPage.Recent) && query.Length==0 ? ProjectOrder.Opened:_catalog.Order;
        var items=_catalog.Query(query,group?.Id,_libraryPage==LibraryPage.Starred,order).ToArray();
        var label=Rail(9);
        label.Children.Add(Copy(name,17,Text,650));
        label.Children.Add(Copy(items.Length.ToString(),12,Sub,540));
        Put(head,label);
        if(_catalogSelection.Count>0)
        {
            Button multi=null!;
            multi=Word(UiF($"已选 {_catalogSelection.Count} 项"),Ui("批量操作"),()=>Menu(multi,CatalogActions(_catalogSelection.ToArray())),108,"\uE712",height:28,fill:Tint);
            Put(head,multi,1);
        }
        else if(group!=null)Put(head,Word(Ui("编辑文件夹"),Ui("名称、颜色或贴纸"),()=>_=EditCatalogGroup(group),103,height:28,fill:Paper),1);
        if(home) Put(head,Word(Ui("查看全部"),Ui("全部项目"),()=>Visit(LibraryPage.All),86,height:28),2);
        else
        {
            Button sort=null!;
            sort=Word(OrderTitles[(int)order],Ui("排序"),()=>Menu(sort,Enum.GetValues<ProjectOrder>().Select(o=>
                (OrderTitles[(int)o],(Action)(()=>{
                    if(_libraryPage==LibraryPage.Recent)_libraryPage=LibraryPage.All;
                    ChangeCatalog(i=>i.Order=o);
                })))),107,"\uE8CB",height:28);
            Put(head,sort,2);
        }
        for(int i=0;i<2;i++)
        {
            bool row=i==1;
            Put(head,ActionKey(Symbol(row ? "\uE8FD":"\uECA5",15,row==_catalog.Rows ? Blue:Sub),
                row ? Ui("剪辑轨迹"):Ui("网格"),()=>ChangeCatalog(index=>index.Rows=row),32,28,row==_catalog.Rows ? Tint:Paper,7),3+i);
        }
        content.Children.Add(head);
        if(items.Length==0)
        {
            var empty=Rail(12,true); empty.HorizontalAlignment=HorizontalAlignment.Center;empty.Margin=new Thickness(0,30,0,20);
            empty.Children.Add(Symbol(_libraryPage==LibraryPage.Starred ? "\uE734":"\uE8B9",32,Sub));
            var message=Copy(query.Length>0 ? Ui("没有匹配的项目") : (_libraryPage==LibraryPage.Starred ? Ui("暂无收藏") : Ui("暂无项目")),15,Sub,580);
            message.HorizontalAlignment=HorizontalAlignment.Center;empty.Children.Add(message);
            if(query.Length>0) empty.Children.Add(Word(Ui("清除搜索"),Ui("清空搜索栏"),()=>_catalogSearch.Text="",112,fill:Tint));
            else if(group!=null) empty.Children.Add(Word(Ui("从全部项目添加"),Ui("拖动项目到文件夹"),()=>Visit(LibraryPage.All),146,fill:Tint));
            else empty.Children.Add(Word(Ui("新建项目"),Ui("新建空项目或从素材开始"),()=>_=CreateBlank(),114,"\uE710",true));
            content.Children.Add(empty);return;
        }
        int columns=_catalog.Rows ? 1:Math.Max(1,_libraryColumns);
        int count=Math.Min(items.Length,home ? Math.Max(columns*2,6):_catalogLimit);
        var grid=Matrix(Enumerable.Repeat(-1d,columns).ToArray(),new double[(count+columns-1)/columns]);
        grid.ColumnSpacing=19;grid.RowSpacing=_catalog.Rows ? 5:20;
        for(int i=0;i<count;i++)
            Put(grid,ProjectTile(items[i],rev),i%columns,i/columns);
        content.Children.Add(grid);
        if(!home && count<items.Length)
            content.Children.Add(Word(Ui("显示更多"),Ui("继续加载项目"),()=>{_catalogLimit+=24;DrawCatalog();},120,fill:Paper));
    }
}

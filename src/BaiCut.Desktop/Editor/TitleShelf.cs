using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml.Media.Imaging;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using System.Diagnostics;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private int _studioPage;
    private string _studioGroup="";
    private bool _standalone;
    private TitlePackage? _dragArt;
    private Guid? _dragPersonal;
    private readonly Dictionary<string,WriteableBitmap> _artPosters=[];
    private readonly SemaphoreSlim _artRenderSlots=new(2);

    private async Task WithTemplate(TitlePackage book,Guid? id,Func<TitlePackage,Task> use)
    {
        try
        {
            var resolved=id.HasValue?await Task.Run(()=>TitleLibrary.Read(id.Value)):book;
            if(!_closed)await use(resolved);
        }
        catch(Exception ex){Notify(ex.Message);}
    }

    private async Task PosterTile(TitleArt art,Image image,string? key,Grid body,Guid? owned)
    {
        if(key!=null&&_artPosters.TryGetValue(key,out var cached)){image.Source=cached;return;}
        await _artRenderSlots.WaitAsync();
        try
        {
            if(_closed||!_binBody.Children.Contains(body))return;
            var px=await Task.Run(()=>
            {
                if(owned is not {} id)return TitlePixels.Poster(art);
                // Decode personal files only inside the bounded poster slot.
                // Keep the 224px image, never the full PNG or audio payload.
                var card=TitleLibrary.Read(id).Parts[0].Card;
                return TitlePixels.Poster(card.Art??new TitleArt("studio",[new(TitleShape.Text,card.Title)]));
            });
            if(_closed||!_binBody.Children.Contains(body))return;
            var bitmap=new WriteableBitmap(px.Box.Width,px.Box.Height);
            using(var target=bitmap.PixelBuffer.AsStream())target.Write(px.Bgra);
            bitmap.Invalidate();image.Source=bitmap;
            if(key!=null)
            {
                if(_artPosters.Count>=40)_artPosters.Remove(_artPosters.First().Key);
                _artPosters[key]=bitmap;
            }
        }
        catch(Exception ex){Program.Trace("Title preview: "+ex.Message);}
        finally{_artRenderSlots.Release();}
    }
    private void OpenStudio(int page=0)
    {
        _studioPage=page;_studioGroup="";_browseCards=true;_shelfText="";_assetLimit=18;
        _shelf=Inspector.Library;_focusMode=false;
        RefreshShelf();FitWorkspace();
    }

    private void StudioShelf(Grid body)
    {
        var top=Put(body,Rail(6,true),0,1);top.Margin=new Thickness(10,2,10,5);
        var row=Matrix([-1,-1,-1]);top.Children.Add(row);
        string[] pages=[Ui("动态标题"),Ui("贴图"),Ui("我的模板")];
        for(int i=0;i<pages.Length;i++)
        {
            int k=i;bool active=i==_studioPage;
            Put(row,ActionKey(Copy(pages[i],11,active?Text:Sub,active?(ushort)690:(ushort)520),
                pages[i],()=>OpenStudio(k),0,24,active?Well:Chrome,6),i);
        }
        var catalog=_studioPage==1?TitleCatalog.Stickers:TitleCatalog.Titles;
        if(_studioPage!=2)
        {
            var categories=Matrix([-1,74]);top.Children.Add(categories);
            Button group=null!;
            string current=_studioGroup.Length==0?Ui("全部分类"):Ui(_studioGroup);
            group=Put(categories,ActionKey(Copy(current+"   ⌄",11.2,Sub,550),Ui("选择素材分类"),()=>
                Menu(group,catalog.Select(x=>x.Group).Distinct().Prepend("").Select(g=>
                    (g==""?Ui("全部分类"):Ui(g),(Action)(()=>{_studioGroup=g;_assetLimit=18;RefreshShelf();})))),0,25,Well,6));
            Put(categories,Word(Ui("新建"),Ui("打开标题工坊"),()=>_=Workshop(null,null),0,height:25,fill:Tint),1).Margin=new Thickness(5,0,0,0);
        }
        else
        {
            var personal=Matrix([-1,-1,-1]);top.Children.Add(personal);
            Put(personal,Word(Ui("新建"),Ui("从空白画布开始"),()=>_=Workshop(null,null),0,height:25,fill:Tint));
            Put(personal,Word(Ui("导入"),Ui("批量导入 .dogsctitle"),()=>_=ImportDesigns(),0,height:25),1);
            Put(personal,Word(Ui("导出"),Ui("将全部模板导出到文件夹"),()=>_=ExportDesigns(null),0,height:25),2);
        }
        var list=Rail(8,true);list.Margin=new Thickness(10,4,10,10);
        var scroller=Put(body,new ScrollViewer{Content=list,HorizontalScrollMode=ScrollMode.Disabled,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto},0,3);
        void Add(TitlePackage book,Guid? owned,int number,Grid grid)
        {
            var part=book.Parts[0];var art=part.Card.Art??new TitleArt("studio",[new(TitleShape.Text,part.Card.Title)]);
            var tile=Matrix(rows:[61,20]);
            var frame=Put(tile,Tile(art.Sticker?0xF2F4F7u:0x25313Bu,8));
            if(art.Sticker&&art.Layers[0].Color>0xEEEEEE)frame.Background=ColorOf(0x465465);
            var poster=new Image{Stretch=Stretch.Uniform,IsHitTestVisible=false,Margin=new Thickness(art.Sticker?5:0)};
            frame.Child=poster;
            _=PosterTile(art,poster,owned==null?art.Preset:null,body,owned);
            var label=Put(tile,Copy(book.Name,10.6,Text,540),0,1);label.HorizontalAlignment=HorizontalAlignment.Center;
            label.TextTrimming=TextTrimming.CharacterEllipsis;
            var button=ActionKey(tile,book.Name+" · "+(book.Duration/90000d).ToString("0.#")+Ui(" s\n点按添加，拖动放置，右键改编"),
                ()=>_=WithTemplate(book,owned,b=>PlaceTitle(b,_standalone)),0,84);
            button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            button.Padding=new Thickness(0);
            Put(grid,button,number%2*2);
            int hover=0;
            Microsoft.UI.Dispatching.DispatcherQueueTimer? clock=null;
            void Still(){++hover;clock?.Stop();clock=null;frame.Child=poster;}
            button.PointerEntered+=async(_,_)=>
            {
                if(Playing)return;
                int id=++hover;
                try
                {
                    await Task.Delay(90);if(_closed||id!=hover||!button.IsLoaded)return;
                    var design=owned is {} personal?(await Task.Run(()=>TitleLibrary.Read(personal))).Parts[0].Card.Art??art:art;
                    double aspect=design.Aspect>0?design.Aspect:16d/9;
                    double w=Math.Min(188,aspect*105),h=w/aspect;
                    var stage=new TitleStage(design,244);
                    await stage.LoadAsync(aspect);
                    if(_closed||id!=hover||!button.IsLoaded)return;
                    var watch=Stopwatch.StartNew();
                    stage.Show(w,h,0,design.Seconds);
                    frame.Child=new Viewbox{Child=stage.Plane,Stretch=Stretch.Uniform,Margin=poster.Margin,IsHitTestVisible=false};
                    clock?.Stop();
                    var timer=clock=DispatcherQueue.CreateTimer();
                    timer.Interval=TimeSpan.FromMilliseconds(33);
                    timer.Tick+=(_,_)=>
                    {
                        if(id!=hover||!button.IsLoaded||_closed||Playing){timer.Stop();if(id==hover)Still();return;}
                        stage.Show(w,h,watch.Elapsed.TotalSeconds%Math.Max(.4,design.Seconds),design.Seconds);
                    };
                    timer.Start();
                }
                catch(Exception ex){ToolTipService.SetToolTip(button,ex.Message);}
            };
            button.PointerExited+=(_,_)=>Still();
            button.Unloaded+=(_,_)=>{++hover;clock?.Stop();clock=null;};
            button.CanDrag=true;button.DragStarting+=(_,e)=>
            {
                _dragArt=book;_dragPersonal=owned;e.AllowedOperations=DataPackageOperation.Copy;e.Data.SetText(book.Name);
            };
            button.DropCompleted+=(_,_)=>{_dragArt=null;_dragPersonal=null;};
            var actions=new MenuFlyout();
            void Option(string name,Action fn)
            {
                var entry=new MenuFlyoutItem{Text=name};entry.Click+=(_,_)=>fn();actions.Items.Add(entry);
            }
            Option(Ui("叠加在当前画面"),()=>_=WithTemplate(book,owned,b=>PlaceTitle(b,false)));
            Option(Ui("独立插入并顺延"),()=>_=WithTemplate(book,owned,b=>PlaceTitle(b,true)));
            if(book.Parts.Count==1)Option(Ui("在标题工坊改编"),()=>_=WithTemplate(book,owned,b=>
            {
                if(b.Parts.Count==1)return Workshop(b.Parts[0].Card,null,b);
                Notify(Ui("组合模板放入时间线后，可逐层编辑。"));return Task.CompletedTask;
            }));
            Option(Ui("导出 .dogsctitle"),()=>_=WithTemplate(book,owned,ExportDesigns));
            if(owned is {} id)
                Option(Ui("移入归档"),()=>
                {
                    try{TitleLibrary.Archive(id);RefreshShelf();Notify(Ui("已归档，已放入工程的片段不受影响。"));}
                    catch(Exception ex){Notify(ex.Message);}
                });
            button.ContextFlyout=actions;
        }

        int version=0;
        async void Populate()
        {
            int current=++version;list.Children.Clear();
            try
            {
                int i=0;Grid pair=Matrix();
                void Push(TitlePackage book,Guid? owned=null)
                {
                    if(i%2==0){pair=Matrix([-1,7,-1]);list.Children.Add(pair);}
                    Add(book,owned,i++,pair);
                }
                bool Match(string name)=>name.Contains(_shelfText.Trim(),StringComparison.OrdinalIgnoreCase);
                int total;
                if(_studioPage==2)
                {
                    var items=(await Task.Run(TitleLibrary.Entries)).Where(e=>Match(e.Info.Name)).ToArray();
                    total=items.Length;
                    foreach(var entry in items.Take(Math.Min(32,_assetLimit)))
                    {
                        if(current!=version||!_binBody.Children.Contains(body))return;
                        // Bind only header values. Placement, hover and export
                        // resolve the complete title at the point of use.
                        long ticks=Math.Max(1,(long)(entry.Info.Duration*90000));
                        var card=new MotionCard("",entry.Info.Name,"");
                        Push(new(entry.Info.Name,[new(card,0,ticks)]),entry.Id);
                    }
                    if(total==0)list.Children.Add(Tip(Ui("右键时间线上的标题，或框选多个动效与音效，再选「存为标题模板」。")));
                }
                else
                {
                    var presets=catalog.Where(p=>(_studioGroup==""||_studioGroup==p.Group)&&
                        (Match(p.Name)||Match(p.Group)||Match(p.Id)||Match(Ui(p.Name))||Match(Ui(p.Group)))).ToArray();
                    total=presets.Length;
                    foreach(var preset in presets.Take(_assetLimit))
                    {
                        // Localize built-in defaults only, never imported or placed text.
                        var choice=English?preset with{Name=Ui(preset.Name),Words=preset.Words.Select(Ui).ToArray()}:preset;
                        Push(TitlePackage.From(choice.Create()));
                    }
                    if(_studioPage==0&&_studioGroup==""&&total<=_assetLimit)
                    {
                        list.Children.Add(SectionLabel(Ui("步骤卡")));
                        foreach(var c in Templates.Where(x=>Match(x.Title)))
                            list.Children.Add(Word(c.Title,Ui("添加步骤卡"),()=>AddCard(c),0,height:24,fill:Well));
                    }
                    if(total==0)list.Children.Add(Tip(Ui("没有匹配的素材。")));
                }
                if(total>i&&(_studioPage!=2||_assetLimit<32))
                    list.Children.Add(Word(Ui("显示更多   ")+i+" / "+total,Ui("加载下一组素材"),()=>{_assetLimit+=18;Populate();},0,height:27,fill:Well));
                else if(_studioPage==2&&total>32)list.Children.Add(Tip(Ui("搜索名称可查看更早的模板。")));
            }
            catch(Exception ex){if(!_closed)Notify(ex.Message);}
        }
        if(_showShelfSearch)
        {
            var query=Put(body,InlineText(_shelfText,Ui("查找标题或贴图")),0,2);query.Margin=new Thickness(10,0,10,5);
            query.TextChanged+=(_,_)=>{_shelfText=query.Text;_assetLimit=18;Populate();};
        }
        Populate();
        var bottom=Put(body,Matrix([-1,-1]),0,4);bottom.Margin=new Thickness(10,4,10,8);
        void Modes()
        {
            bottom.Children.Clear();
            for(int i=0;i<2;i++)
            {
                bool insert=i==1,on=_standalone==insert;
                Put(bottom,ActionKey(Copy(insert?Ui("独立插入"):Ui("叠加画面"),11,on?Blue:Sub,600),
                    insert?Ui("在播放头插入独立片段并顺延时间线"):Ui("不改变原片时长"),()=>{_standalone=insert;Modes();},0,26,on?Tint:Well,7),i);
            }
        }
        Modes();
    }
}

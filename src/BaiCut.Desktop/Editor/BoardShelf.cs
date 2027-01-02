using System.Diagnostics;
using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.Storage.Pickers;
using Windows.Foundation;
using Windows.Media.Editing;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private sealed partial class CreationBoard
    {
        private readonly Grid _drawer=Matrix(rows:[46,39,41,-1,49]);
        private readonly TextBox _query=new(){PlaceholderText=Ui("搜索本项目"),FontSize=13,CornerRadius=new(8),Margin=new(15,3,15,3)};
        private readonly StackPanel _files=Rail(5,true);
        private readonly Grid _filter=new(),_bottom=new();
        private Button _openShelf=null!;
        private DateTime? _day;
        private bool _inbox;
        private int _pageStart;
        private string? _picked;
        private readonly Dictionary<string,ImageSource> _images=new(StringComparer.OrdinalIgnoreCase);
        private readonly SemaphoreSlim _covers=new(2);
        private readonly Dictionary<string,VideoAsset> _known=new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _hidden=new(StringComparer.OrdinalIgnoreCase);
        private readonly List<BoardMedia> _existing=[];

        private static BoardMedia Asset(VideoAsset source)=>new(AppStorage.StorePath(source.Path),Path.GetFileNameWithoutExtension(source.Path),
            BoardKind.Video,source.Duration,File.GetLastWriteTime(source.Path));

        private void IndexProject()
        {
            _known.Clear();_hidden.Clear();_existing.Clear();
            if(!e.Ready)return;
            foreach(var clip in e.Edit.Clips)
            {
                if(!e._assets.TryGetValue(clip.SourceId,out var source)||source.TitleCanvas!=null)continue;
                if(clip.HasMask)_hidden.Add(source.Path);
                if(_known.TryAdd(source.Path,source))_existing.Add(Asset(source));
            }
            foreach(var track in e._tracks.Values.DistinctBy(t=>t.Source))
            {
                if(track.Kind is not (LayerType.Audio or LayerType.Photo or LayerType.Video))continue;
                var kind=track.Kind==LayerType.Photo?BoardKind.Photo:track.Kind==LayerType.Audio?BoardKind.Audio:BoardKind.Video;
                _existing.Add(new(AppStorage.StorePath(track.Source),Path.GetFileNameWithoutExtension(track.Source),kind,
                    kind==BoardKind.Photo?4*90000:track.Duration,File.GetLastWriteTime(track.Source)));
            }
        }

        private IEnumerable<BoardMedia> Media()
        {
            var target=_inbox?"":Group;
            var owned=_index.Media.Where(m=>BoardStore.Same(m.Group,target));
            if(!_inbox)
            {
                var recordings=new Dictionary<string,BoardMedia>(StringComparer.OrdinalIgnoreCase);
                foreach(var item in _index.Media)if(item.Kind==BoardKind.Recording)recordings.TryAdd(item.Key,item);
                var imported=_existing.Select(m=>recordings.GetValueOrDefault(m.Key,m));
                owned=owned.Concat(imported).Concat(_page.Nodes.Where(n=>n.Part!=null).Select(n=>n.Part!.Media));
            }
            return owned.DistinctBy(m=>m.Key,StringComparer.OrdinalIgnoreCase).OrderByDescending(m=>m.Time);
        }

        private void BuildDrawer()
        {
            IndexProject();
            Put(_middle,_drawer);
            _drawer.Width=304;_drawer.Background=ColorOf(Raised);
            _drawer.BorderBrush=ColorOf(Faint);_drawer.BorderThickness=new(0,0,1,0);
            var title=Put(_drawer,Matrix([25,-1,64]));title.Margin=new(17,5,12,0);
            Put(title,Mark("media",19));Put(title,Copy(Ui("项目素材"),16,Text,660),1);
            Put(title,Labeled("left",Ui("收起"),Ui("收起素材栏"),()=>Drawer(false),62,29,Sub),2);
            Put(_drawer,_query,0,1);Put(_drawer,_filter,0,2);
            _query.TextChanged+=(_,_)=>{_pageStart=0;FillDrawer(false);};
            var scroll=Put(_drawer,new ScrollViewer{Content=_files,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled},0,3);
            _files.Margin=new(9,3,9,10);
            _bottom.BorderBrush=ColorOf(Faint);_bottom.BorderThickness=new(0,1,0,0);
            Put(_drawer,_bottom,0,4);
            _filter.Margin=new(11,2,14,2);
        }

        private void Drawer(bool show)
        {
            if(_expanded)Expand(false);
            _drawer.Visibility=show?Visibility.Visible:Visibility.Collapsed;
            _openShelf.Visibility=show?Visibility.Collapsed:Visibility.Visible;
            if(show)InterfaceMotion.Page(_drawer,-1);
        }

        private void FillDrawer(bool controls=true)
        {
            if(!Alive)return;
            if(controls)
            {
                _filter.Children.Clear();_bottom.Children.Clear();
                var group=Put(_filter,Rail(3));group.HorizontalAlignment=HorizontalAlignment.Left;
                void Filter(string label,DateTime? day)
                {
                    bool selected=_day==day;
                    group.Children.Add(Labeled("",label,label,()=>{_day=day;_pageStart=0;FillDrawer();},48,27,
                        selected?AccentBlue:Sub,selected?Tint:null));
                }
                Filter(Ui("全部"),null);Filter(Ui("今天"),DateTime.Today);
                var date=Put(_filter,new CalendarDatePicker{PlaceholderText=Ui("按日期"),Date=_day.HasValue?new DateTimeOffset(_day.Value):null,
                    Width=135,MinWidth=90,Height=31,FontSize=12,HorizontalAlignment=HorizontalAlignment.Right,
                    VerticalAlignment=VerticalAlignment.Center,CornerRadius=new(7),BorderThickness=new(0),Background=ColorOf(Well)});
                date.DateChanged+=(_,args)=>{_day=args.NewDate?.Date;_pageStart=0;FillDrawer();};
                var rail=Put(_bottom,Rail(8));rail.HorizontalAlignment=HorizontalAlignment.Center;
                rail.Children.Add(Labeled("plus",Ui("导入素材"),Ui("导入素材   Ctrl+I"),()=>_=PickFiles(),112,31,Text,null,16,13));
                rail.Children.Add(Line(true));
                string caption=_inbox?Ui("返回项目"):Ui("待整理")+"   "+_index.Media.Count(m=>m.Group=="");
                rail.Children.Add(Labeled(_inbox?"left":"folder",caption,caption,()=>
                {
                    _inbox=!_inbox;_pageStart=0;_picked=null;_day=null;
                    _query.PlaceholderText=_inbox?Ui("搜索待整理"):Ui("搜索本项目");_query.Text="";FillDrawer();
                },131,31,_inbox?AccentBlue:Text,_inbox?Tint:null,16,13));
            }
            _files.Children.Clear();
            var query=_query.Text.Trim();
            var all=Media().Where(m=>(_day==null||m.Time.Date==_day)&&m.Title.Contains(query,StringComparison.OrdinalIgnoreCase)).ToArray();
            if(all.Length==0)
            {
                var prompt=Copy(_inbox?Ui("没有待整理的素材"):_day!=null||query!=""?Ui("没有匹配的素材"):Ui("拖入素材，或录制第一段画面"),12.5,Sub);
                prompt.Margin=new(10,19,0,8);_files.Children.Add(prompt);
                _files.Children.Add(Labeled("\uE714",Ui("开始录制"),Ui("录完自动归入当前项目"),e.StartRecorder,0,34,AccentBlue,Tint));
                return;
            }
            const int size=20;
            if(_pageStart>=all.Length)_pageStart=0;
            if(!all.Any(m=>BoardStore.Same(m.Key,_picked)))_picked=all[_pageStart].Key;
            if(_pageStart>0)_files.Children.Add(Word(Ui("上一页"),Ui("上一页"),()=>{_pageStart-=size;FillDrawer(false);},0));
            foreach(var media in all.Skip(_pageStart).Take(size))_files.Children.Add(MediaRow(media));
            if(_pageStart+size<all.Length)_files.Children.Add(Word(Ui("下一页"),Ui("下一页"),()=>{_pageStart+=size;FillDrawer(false);},0));
        }

        private FrameworkElement MediaRow(BoardMedia media)
        {
            bool picked=BoardStore.Same(media.Key,_picked);
            var row=Matrix([112,9,-1,25],[24,22,picked?29:13]);
            row.Padding=new(9,8,6,8);row.Background=ColorOf(picked?Tint:Raised);row.CornerRadius=new(10);
            var cover=Put(row,Thumbnail(media,media.Duration>0?Stamp(media.Duration):null));
            Grid.SetRowSpan(cover,3);
            var title=Put(row,Copy(media.Title,13,Text,640),2);
            title.VerticalAlignment=VerticalAlignment.Center;
            string source=media.Kind switch{BoardKind.Recording=>Ui("录制"),BoardKind.Generated=>Ui("生成"),
                BoardKind.Photo=>Ui("图片"),BoardKind.Audio=>Ui("音频"),_=>Ui("视频")};
            var when=media.Time.ToString(media.Time.Date==DateTime.Today?"HH:mm":"MM/dd HH:mm");
            var sub=Put(row,Copy(when+"  "+source,11.3,Sub),2,1);Grid.SetColumnSpan(sub,2);
            var hit=Put(row,ActionKey(new Grid(),media.Title,()=>{if(picked)_=PlaceMedia(media);else{_picked=media.Key;FillDrawer(false);}},0,picked?75:59));
            Grid.SetRowSpan(hit,3);Grid.SetColumnSpan(hit,4);
            hit.CanDrag=true;
            hit.DragStarting+=(_,a)=>{_dragMedia=media;a.AllowedOperations=DataPackageOperation.Copy;a.Data.SetText("BaiCut/board");};
            hit.DropCompleted+=(_,_)=>_dragMedia=null;
            Button more=null!;
            more=Put(row,Glyph("\uE712",Ui("素材操作"),()=>e.Menu(more,AssetMenu(media)),13,24,Sub),3);
            if(picked)
            {
                var actions=Put(row,Rail(4),2,2);Grid.SetColumnSpan(actions,2);
                actions.Children.Add(Word(_inbox?Ui("归入项目"):Ui("放到板上"),Ui("放到当前创作板"),()=>_=PlaceMedia(media),73,primary:true,height:24));
                Button move=null!;
                move=Labeled("",Ui("移至…"),Ui("移至项目"),()=>e.Menu(move,Destinations(media)),53,24,Sub);
                actions.Children.Add(move);
            }
            return row;
        }

        private IEnumerable<(string,Action)> AssetMenu(BoardMedia m)
        {
            yield return (Ui("放到板上"),()=>_=PlaceMedia(m));
            yield return (Ui("查看原文件"),()=>RevealFile(m));
            foreach(var target in Destinations(m))yield return target;
        }

        private IEnumerable<(string,Action)> Destinations(BoardMedia m)
        {
            if(_inbox)yield return (Ui("移至当前项目"),()=>_=Move(m,key));
            else yield return (Ui("移至待整理"),()=>_=Move(m,""));
            ProjectEntry[] recent;
            try{recent=RecordingDestinations();}catch{recent=[];}
            foreach(var p in recent.Where(p=>!BoardStore.Same(_index.Group(p.Key),Group)))
                yield return (Ui("移至「")+p.Title+"」",()=>_=Move(m,p.Key));
            yield return (Ui("移至新项目…"),async ()=>
            {
                string? name=await Ask(Ui("新项目名称"),"",70);
                if(!string.IsNullOrWhiteSpace(name))try{await Move(m,await QuickProject(name));}catch(Exception ex){e.Notify(ex.Message);}
            });
        }

        private async Task Move(BoardMedia media,string destination)
        {
            try
            {
                _index=await Task.Run(()=>BoardStore.Change(db=>
                {
                    if(db.Media.Any(m=>BoardStore.Same(m.Group,media.Group)&&BoardStore.Same(m.Key,media.Key)))db.Move(media,destination);
                    else db.Add(destination,media);
                }));
                if(!Alive)return;
                FillDrawer();e.Notify(Ui("已更新归属，原文件和已有剪辑不变。"));
            }
            catch(Exception ex){e.Notify(ex.Message);}
        }

        private void RevealFile(BoardMedia m)
        {
            try
            {
                if(!File.Exists(m.Path))throw new FileNotFoundException(Ui("原文件已移动。"));
                var p=new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe")){UseShellExecute=false};
                p.ArgumentList.Add("/select,");p.ArgumentList.Add(m.Path);using var proc=Process.Start(p);
            }
            catch(Exception ex){e.Notify(ex.Message);}
        }

        private async Task PickFiles()
        {
            if(!Alive||e._dialog||Busy)return;
            try
            {
                e._dialog=true;
                var picker=new FileOpenPicker{SuggestedStartLocation=PickerLocationId.VideosLibrary};
                WinRT.Interop.InitializeWithWindow.Initialize(picker,e._hwnd);
                foreach(var ext in Formats.Concat(Photos).Concat(Sounds).Distinct())picker.FileTypeFilter.Add(ext);
                var selected=await picker.PickMultipleFilesAsync();
                if(selected.Count>0&&Alive)await Import(selected.Select(f=>f.Path));
            }
            catch(Exception ex){e.Notify(ex.Message);}
            finally{e._dialog=false;}
        }

        internal bool Accepts(DragEventArgs args)=>_dragMedia!=null||args.DataView.Contains(StandardDataFormats.StorageItems);
        internal async Task Drop(DragEventArgs args)
        {
            if(!Alive||Busy||e._dialog)return;
            var point=args.GetPosition(_desk);
            try
            {
                if(_dragMedia is {} local){_dragMedia=null;await PlaceMedia(local,point);}
                else if(args.DataView.Contains(StandardDataFormats.StorageItems))
                    await Import((await args.DataView.GetStorageItemsAsync()).OfType<StorageFile>().Select(f=>f.Path),point);
            }
            catch(Exception ex){e.Notify(ex.Message);}
        }

        private async Task Paste()
        {
            try
            {
                var data=Clipboard.GetContent();
                if(data.Contains(StandardDataFormats.StorageItems))await Import((await data.GetStorageItemsAsync()).OfType<StorageFile>().Select(f=>f.Path));
                else if(data.Contains(StandardDataFormats.Bitmap))await Import([await ClipboardImage(data)]);
                else if(data.Contains(StandardDataFormats.Text))await Note(null,await data.GetTextAsync());
            }
            catch(Exception ex){e.Notify(ex.Message);}
        }

        internal static async Task<BoardMedia> Inspect(string path,bool generated=false)
        {
            if(!BoardStore.Local(path)||!File.Exists(path))throw new IOException(Ui("请选择已保存在本机的素材。"));
            var ext=Path.GetExtension(path).ToLowerInvariant();
            var kind=Photos.Contains(ext)?BoardKind.Photo:Sounds.Contains(ext)?BoardKind.Audio:
                Formats.Contains(ext)?generated?BoardKind.Generated:BoardKind.Video:throw new InvalidDataException(Ui("不支持这种素材格式。"));
            var file=await StorageFile.GetFileFromPathAsync(path);
            long length=kind switch
            {
                BoardKind.Photo=>360000,
                BoardKind.Audio=>EditSession.Ticks((await file.Properties.GetMusicPropertiesAsync()).Duration),
                _=>EditSession.Ticks((await file.Properties.GetVideoPropertiesAsync()).Duration)
            };
            if(length<=0&&kind!=BoardKind.Audio)length=(await VideoAsset.Load(path)).Duration;
            if(length<=0)length=(await StudioTrack.Load(path,LayerType.Audio)).Duration;
            return new(AppStorage.StorePath(path),Path.GetFileNameWithoutExtension(path),kind,length,DateTimeOffset.Now);
        }

        private async Task Import(IEnumerable<string> paths,Point? point=null,bool generated=false)
        {
            if(!Alive||Busy)return;
            _busy=true;
            try
            {
                var list=paths.Distinct(StringComparer.OrdinalIgnoreCase).Take(129).ToArray();
                if(list.Length>128)throw new IOException(Ui("一次最多导入 128 份素材。"));
                var batch=new List<BoardMedia>();string? problem=null;
                foreach(var path in list)
                {
                    if(!Alive)return;
                    try{batch.Add(await Inspect(path,generated));}catch(Exception ex){problem=ex.Message;}
                }
                if(batch.Count==0){e.Notify(problem??Ui("未选择素材。"));return;}
                _index=await Task.Run(()=>BoardStore.Change(db=>{foreach(var item in batch)db.Add(key,item);}));
                if(!Alive)return;
                _inbox=false;_day=null;_pageStart=0;_picked=batch[0].Key;_query.Text="";FillDrawer();
                if(_expanded)Expand(false);
                Unfocus();
                if(point!=null||generated||batch.Count<=6)AddNodes(batch,point);
                else Drawer(true);
                if(problem!=null)e.Notify(UiF($"已导入 {batch.Count} 份，有 {list.Length-batch.Count} 份未能读取。"));
            }
            finally{_busy=false;}
        }

        private async Task PlaceMedia(BoardMedia item,Point? p=null)
        {
            if(!Alive||Busy)return;
            try
            {
                if(item.Duration==0)item=item with{Duration=(await Inspect(item.Path)).Duration};
                if(!Alive)return;
                if(_inbox)
                {
                    await Move(item,key);
                    if(!Alive||!_index.Media.Any(m=>BoardStore.Same(m.Group,Group)&&BoardStore.Same(m.Key,item.Key)))return;
                    _inbox=false;FillDrawer();
                }
                if(_expanded)Expand(false);
                AddNodes([item],p);
            }
            catch(Exception ex){e.Notify(ex.Message);}
        }

        private FrameworkElement Thumbnail(BoardMedia media,string? badge=null,long at=0,int pixels=320)
        {
            var thumb=new Grid{CornerRadius=new(7),Background=ColorOf(Well),IsHitTestVisible=false};
            if(media.Kind==BoardKind.Audio||_hidden.Contains(media.Path))
                Put(thumb,Mark(media.Kind==BoardKind.Audio?"wave":"eyeOff",24,Sub));
            else
            {
                var image=Put(thumb,new Image{Stretch=Stretch.UniformToFill});
                string cache=pixels==320&&at==0?media.Key:media.Key+"|"+pixels+"|"+at;
                if(_images.TryGetValue(cache,out var prior))image.Source=prior;
                else if(pixels==320&&_known.TryGetValue(media.Path,out var asset)&&e._thumbs.TryGetValue(asset.Id,out var frames)&&frames.Length>0&&at>0)
                    image.Source=frames[Math.Clamp((int)((double)at/asset.Duration*frames.Length),0,frames.Length-1)];
                else
                {
                    // A cover is already useful while a frame-accurate tile waits
                    // behind a large seek. Keep it until the replacement is ready.
                    if(_images.TryGetValue(media.Key,out var cover))image.Source=cover;
                    image.Loaded+=async (_,_)=>await LoadCover(media,image,cache,pixels,at);
                }
            }
            if(!string.IsNullOrEmpty(badge))
            {
                var time=Put(thumb,Tile(0x101620,5));time.Background=ColorOf(0x101620,188);
                time.HorizontalAlignment=HorizontalAlignment.Right;time.VerticalAlignment=VerticalAlignment.Bottom;
                time.Margin=new(5);time.Padding=new(5,1,5,2);time.Child=ClockText(badge,10.5,White,560);
            }
            return thumb;
        }

        private long _coverPixels;
        private async Task LoadCover(BoardMedia media,Image target,string cache,int pixels,long at)
        {
            if(!Alive)return;
            await Task.Yield();
            try
            {
                await _covers.WaitAsync(_cancel.Token);
                try
                {
                    if(!Alive||!target.IsLoaded)return;
                    if(_images.TryGetValue(cache,out var prior)){target.Source=prior;return;}
                    if(target.Source==null&&_images.TryGetValue(media.Key,out var cover))target.Source=cover;
                    var file=await StorageFile.GetFileFromPathAsync(media.Path);
                    var bmp=new BitmapImage{DecodePixelWidth=pixels,DecodePixelType=DecodePixelType.Physical};
                    using var thumb=at>0&&media.Kind!=BoardKind.Photo?null:await file.GetThumbnailAsync(media.Kind==BoardKind.Photo?ThumbnailMode.PicturesView:ThumbnailMode.VideosView,(uint)pixels,ThumbnailOptions.ResizeThumbnail);
                    if(!Alive||!target.IsLoaded)return;
                    if(thumb?.Type==ThumbnailType.Image)await bmp.SetSourceAsync(thumb);
                    else if(media.Kind==BoardKind.Photo){using var stream=await file.OpenReadAsync();await bmp.SetSourceAsync(stream);}
                    else
                    {
                        var asset=_known.GetValueOrDefault(media.Path)??await VideoAsset.Load(media.Path);
                        var fit=new CaptureSize(pixels,pixels).Fit(asset.Width,asset.Height);
                        long tick=at==0?asset.Duration/4:Math.Min(at,asset.Duration-1);
                        using var stream=await asset.Original().GetThumbnailAsync(EditSession.Time(tick),fit.Width,fit.Height,VideoFramePrecision.NearestFrame);
                        await bmp.SetSourceAsync(stream);
                    }
                    if(!Alive||!target.IsLoaded)return;
                    if(_images.TryGetValue(cache,out prior)){target.Source=prior;return;}
                    _coverPixels+=(long)bmp.PixelWidth*bmp.PixelHeight;
                    while(_images.Count>0&&(_images.Count>=36||_coverPixels>3_000_000))
                    {
                        var oldest=_images.First();_images.Remove(oldest.Key);
                        if(oldest.Value is BitmapImage tile)_coverPixels-=(long)tile.PixelWidth*tile.PixelHeight;
                    }
                    target.Source=_images[cache]=bmp;
                }
                finally{_covers.Release();}
            }
            catch(Exception){/* Missing originals stay listed. Opening shows the precise error. */}
        }
    }
}

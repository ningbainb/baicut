using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.FileProperties;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private sealed record ShelfArchive(string Group,Dictionary<string,BoardMedia> Items,BoardMedia[] Extra,int InboxCount);
    private ShelfArchive? _archive;
    private FileSystemWatcher? _shelfWatcher;
    private string? _archiveProject;
    private int _archiveGeneration,_readSources;
    private bool _shelfInbox,_favoritesOnly;
    private readonly Dictionary<string,BitmapImage> _shelfCovers=new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _shelfCoverSlots=new(2);
    private readonly List<(string Key,Border Tile)> _mediaSelection=[];
    private readonly Dictionary<string,Image> _liveCovers=new(StringComparer.OrdinalIgnoreCase);

    private void UpdateShelfCover(VideoAsset asset,ImageSource cover)
    {
        if(_shelf==Inspector.Library&&!_browseCards&&_liveCovers.TryGetValue(AppStorage.StorePath(asset.Path),out var image))
            image.Source=cover;
    }
    private double _mediaScroll;
    private ScrollViewer? _mediaScrollHost;
    private EditSnapshot? _mediaSnapshot;
    private int _mediaPage;
    private int _coverVersion;
    private bool _hasArchive;
    private void StopShelfArchive()
    {
        if(!_hasArchive)return;
        _hasArchive=false;
        _archiveGeneration++;_coverVersion++;
        _shelfWatcher?.Dispose();_shelfWatcher=null;
        _archive=null;_mediaSnapshot=null;_mediaSelection.Clear();_liveCovers.Clear();_mediaScrollHost=null;
        _shelfCovers.Clear();
    }

    private void SyncShelfArchive()
    {
        if(_shelf!=Inspector.Library||_closed||_loading||_board!=null)
        {
            StopShelfArchive();return;
        }
        bool changed=_archiveProject!=_project;
        if(changed)
        {
            _shelfInbox=false;_favoritesOnly=false;_mediaScroll=0;_mediaPage=0;_archive=null;
            _shelfText="";_showShelfSearch=false;_filterAssets=0;
        }
        if(_hasArchive&&!changed&&_readSources==_assets.Count)return;
        _hasArchive=true;_archiveProject=_project;_readSources=_assets.Count;
        if(_shelfWatcher==null)
        {
            try
            {
                Directory.CreateDirectory(BoardStore.Home);
                var q=DispatcherQueue;
                _shelfWatcher=new(BoardStore.Home,"index.json"){NotifyFilter=NotifyFilters.FileName|NotifyFilters.LastWrite};
                void Pending(object sender,FileSystemEventArgs args)
                {
                    if(_closed)return;
                    q.TryEnqueue(()=>{if(sender==_shelfWatcher)ReadShelfArchive(true);});
                }
                _shelfWatcher.Created+=Pending;_shelfWatcher.Renamed+=Pending;
                _shelfWatcher.Changed+=Pending;_shelfWatcher.Deleted+=Pending;
                _shelfWatcher.EnableRaisingEvents=true;
            }
            catch(IOException){_shelfWatcher?.Dispose();_shelfWatcher=null;}
            catch(UnauthorizedAccessException){_shelfWatcher?.Dispose();_shelfWatcher=null;}
        }
        ReadShelfArchive(false);
    }

    private async void ReadShelfArchive(bool debounce)
    {
        int ticket=++_archiveGeneration;
        bool Valid()=>ticket==_archiveGeneration&&_hasArchive&&!_closed&&_shelf==Inspector.Library&&_project==_archiveProject;
        try
        {
            if(debounce)await Task.Delay(165);
            if(!Valid())return;
            string key=_project==null?"":AppStorage.StorePath(_project);
            bool inbox=_shelfInbox;
            var files=_assets.Values.Select(a=>AppStorage.StorePath(a.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var data=await Task.Run(()=>{
                var db=BoardStore.Library();
                var group=db.Group(key);
                int count=0;
                var known=new Dictionary<string,BoardMedia>(StringComparer.OrdinalIgnoreCase);
                var extra=new List<BoardMedia>();
                foreach(var media in db.Media)
                {
                    if(media.Kind is not (BoardKind.Recording or BoardKind.Video or BoardKind.Generated))continue;
                    if(media.Group.Length==0&&media.Kind==BoardKind.Recording)count++;
                    if(files.Contains(media.Key))
                    {
                        if(BoardStore.Same(group,media.Group))known[media.Key]=media;
                        else if(media.Kind==BoardKind.Recording)known.TryAdd(media.Key,media);
                    }
                    if(inbox?media.Group.Length==0&&media.Kind==BoardKind.Recording:
                       group.Length>0&&BoardStore.Same(group,media.Group)&&!files.Contains(media.Key))
                        extra.Add(media);
                }
                extra.Sort((a,b)=>b.Time.CompareTo(a.Time));
                return new ShelfArchive(group,known,extra.ToArray(),count);
            });
            if(!Valid()||_shelfInbox!=inbox)return;
            var old=_archive;_archive=data;
            if(!_browseCards&&(old!=null||data.Items.Count>0||data.Extra.Length>0||_filterAssets==1))
                RefreshShelf();
        }
        catch(Exception){if(Valid())Notify(Ui("项目归档暂时不可用，已打开的素材仍可编辑。"));}
    }

    private void PaintMediaSelection()
    {
        foreach(var item in _mediaSelection)
        {
            bool on=BoardStore.Same(_sourceMonitor?.Media.Key,item.Key);
            item.Tile.BorderBrush=ColorOf(on?AccentBlue:Faint);
            item.Tile.BorderThickness=new(on?2:.65);
        }
    }

    private async Task ShelfCover(BoardMedia item,Image image,int version)
    {
        bool Active()=>!_closed&&_coverVersion==version&&image.IsLoaded;
        if(!Active())return;
        if(_shelfCovers.TryGetValue(item.Key,out var hit)){image.Source=hit;return;}
        await _shelfCoverSlots.WaitAsync();
        try
        {
            if(!Active())return;
            var file=await StorageFile.GetFileFromPathAsync(item.Path);
            using var thumb=await file.GetThumbnailAsync(ThumbnailMode.VideosView,176,ThumbnailOptions.ResizeThumbnail);
            if(!Active()||thumb?.Type!=ThumbnailType.Image)return;
            var bmp=new BitmapImage{DecodePixelType=DecodePixelType.Physical};
            await bmp.SetSourceAsync(thumb);
            if(!Active()||image.Source!=null||bmp.PixelWidth>352||bmp.PixelHeight>352)return;
            if(_shelfCovers.Count>=36)_shelfCovers.Remove(_shelfCovers.Keys.First());
            image.Source=_shelfCovers[item.Key]=bmp;
        }
        catch(Exception){/* Offline media keeps its label and can be relinked later. */}
        finally{_shelfCoverSlots.Release();}
    }

    private async Task<bool> EnsureMediaProject()
    {
        if(_project!=null)return true;
        if(!Ready)return false;
        if(_autoSave&&Dirty&&!await SaveSnapshot(null,true))return false;
        return !_closed&&(_project!=null||await SaveProject())&&_project!=null;
    }

    private async Task EditShelfItem(BoardMedia media,bool rename)
    {
        if(_dialog||_closed||_loading)return;
        string? title=null;
        if(rename)
        {
            _dialog=true;
            try
            {
                var box=InlineText(media.Title,Ui("素材名称"));box.MaxLength=100;
                var ask=new ContentDialog{XamlRoot=_root.XamlRoot,Title=Ui("重命名素材"),Content=box,
                    PrimaryButtonText=Ui("保存"),CloseButtonText=Ui("取消"),DefaultButton=ContentDialogButton.Primary};
                if(await ShowSheet(ask)!=ContentDialogResult.Primary||box.Text.Trim().Length==0)return;
                title=box.Text.Trim();
            }
            finally{_dialog=false;}
        }
        try
        {
            if(!_shelfInbox&&!await EnsureMediaProject())return;
            string key=_shelfInbox||_project==null?"":AppStorage.StorePath(_project);
            await Task.Run(()=>BoardStore.Change(db=>{
                var group=db.Group(key);
                int slot=db.Media.FindIndex(m=>BoardStore.Same(media.Key,m.Key)&&BoardStore.Same(group,m.Group));
                var prior=slot<0?media with{Group=group}:db.Media[slot];
                var update=title!=null?prior with{Title=title}:prior with{Favorite=!prior.Favorite};
                if(slot<0)db.Media.Add(update);else db.Media[slot]=update;
            }));
            if(!_closed){SyncShelfArchive();ReadShelfArchive(true);}
        }
        catch(Exception ex){if(!_closed)Notify(Ui("无法保存素材信息。")+ex.Message);}
    }

    private BoardPart ShelfSelection(BoardMedia video)=>_sourceMonitor is {} m&&BoardStore.Same(m.Media.Key,video.Key)
        ?m.Selection:new BoardPart(video,0,video.Duration);

    private async Task ImportShelfVideos()
    {
        if(_loading||_dialog||_closed||_take!=null)return;
        ReturnToEdit();PausePlayback();
        try
        {
            if(!await EnsureMediaProject()||_project==null)return;
            string project=_project;
            _dialog=true;
            var picker=new Windows.Storage.Pickers.FileOpenPicker();
            WinRT.Interop.InitializeWithWindow.Initialize(picker,_hwnd);
            foreach(var ext in Formats)picker.FileTypeFilter.Add(ext);
            var files=await picker.PickMultipleFilesAsync();
            if(files.Count==0||_closed)return;
            if(files.Count>128)throw new IOException(Ui("一次最多导入 128 份素材。"));
            var items=new List<BoardMedia>();
            foreach(var file in files)
            {
                if(_closed||_project!=project)return;
                if(NeedsLocalCopy(file))throw new IOException(Ui("请选择已保存在本机的素材。"));
                items.Add(await CreationBoard.Inspect(file.Path));
            }
            string key=AppStorage.StorePath(project);
            await Task.Run(()=>BoardStore.Change(db=>{foreach(var item in items)db.Add(key,item);}));
            if(_closed||_project!=project)return;
            _shelfInbox=_favoritesOnly=_browseCards=false;_filterAssets=_mediaPage=0;_shelfText="";_mediaScroll=0;
            RefreshShelf();ReadShelfArchive(true);Notify(Ui("素材已加入项目，时间线未改动。"));
        }
        catch(Exception ex){if(!_closed)Notify(Ui("导入失败。")+ex.Message);}
        finally{_dialog=false;}
    }

    private async void PreviewTrackFile(StudioTrack asset)
    {
        if(_dialog||_closed)return;
        try
        {
            if(asset.Kind==LayerType.Video)
            {
                PreviewSource(new(AppStorage.StorePath(asset.Source),Path.GetFileNameWithoutExtension(asset.Source),
                    BoardKind.Video,asset.Duration,default));return;
            }
            ReturnToEdit();PausePlayback();
            if(asset.Kind!=LayerType.Photo)
            {
                InteractionAudio.AuditionFile(asset.Source,()=>DispatcherQueue.TryEnqueue(RefreshShelf));
                RefreshShelf();return;
            }
            _dialog=true;
            var image=new Image{Source=new BitmapImage(new Uri(asset.Source)){DecodePixelWidth=640},Stretch=Stretch.Uniform,Width=410,MaxHeight=360};
            try
            {
                await ShowSheet(new ContentDialog{XamlRoot=_root.XamlRoot,Content=image,Title=Ui("原片预览"),CloseButtonText=Ui("返回成片")});
            }
            finally{_dialog=false;}
        }
        catch(Exception ex){if(!_closed)Notify(ex.Message);}
    }

    private void LocateSource(int index)
    {
        if(!Ready||index<0||index>=Edit.Clips.Count)return;
        ReturnToEdit();PausePlayback();_session!.Select(index);
        Seek(Edit.At(index));FollowCursor(true);DrawInspector();DrawTimeline();
    }
    private sealed class SourceUse
    {
        public int First=-1,Count;
        public bool Hidden;
        public readonly List<(long Start,long End)> Spans=[];
        public void Add(EditClip clip,int number)
        {
            if(First<0)First=number;
            Hidden|=clip.HasMask;Count++;
            // A compact range hint, capped at one segment per pixel.
            Spans.Add((clip.Start,clip.Start+clip.Length));
        }
    }

    private Dictionary<string,SourceUse> Usage()
    {
        var uses=new Dictionary<string,SourceUse>(StringComparer.OrdinalIgnoreCase);
        if(Ready)for(int i=0;i<Edit.Clips.Count;i++)
        {
            var clip=Edit.Clips[i];var path=_assets[clip.SourceId].Path;
            if(!uses.TryGetValue(path,out var use))uses.Add(path,use=new());
            use.Add(clip,i);
        }
        return uses;
    }

    private static void ShowUsedRange(Grid preview,SourceUse use,int width,long duration)
    {
        if(duration<=0)return;
        var strip=new Canvas{Background=ColorOf(0x141720,162),Height=4,
            VerticalAlignment=VerticalAlignment.Bottom,IsHitTestVisible=false};
        double scale=(width-2d)/duration;
        double left=-1,right=-1;
        void Draw()
        {
            if(left<0)return;
            var mark=Pin(strip,Tile(0x5DE2AA,1),left,1);
            mark.Width=Math.Max(1,right-left);mark.Height=2;
        }
        foreach(var span in use.Spans.OrderBy(s=>s.Start))
        {
            double start=Math.Floor(span.Start*scale),end=Math.Ceiling(span.End*scale);
            if(start>right){Draw();left=start;}
            right=Math.Max(right,end);
        }
        Draw();Put(preview,strip);
    }

    private static string MediaName(BoardMedia media)
    {
        if(media.Kind==BoardKind.Recording&&media.Time!=default&&
            media.Title==Path.GetFileNameWithoutExtension(media.Path))
            return UiF($"{media.Time:HH:mm:ss} 录制");
        return media.Title;
    }

    private ShelfItem MovieItem(BoardMedia media,SourceUse? used,ImageSource? cover)
    {
        var name=MediaName(media);
        void Click()
        {
            if(used?.Hidden==true)LocateSource(used.First);else PreviewSource(media);
        }
        void Add()=>_=PlaceSource(ShelfSelection(media),null);
        return new(name,media.Kind==BoardKind.Recording?Ui("录制"):Ui("视频"),used?.Hidden==true?null:cover,
            media.Duration>0?Stamp(media.Duration):"",Click,Add,Movie:media,Usage:used);
    }

    private void BindMovie(Button key,Grid tile,Grid picture,Border face,ShelfItem entry,int width)
    {
        var media=entry.Movie!;
        bool hidden=entry.Usage?.Hidden==true;
        _mediaSelection.Add((media.Key,face));
        if(entry.Thumbnail==null&&!hidden)
        {
            var pic=_liveCovers[media.Key]=new Image{Stretch=Stretch.UniformToFill};
            picture.Children.Insert(Math.Min(1,picture.Children.Count),pic);
            int version=_coverVersion;
            pic.Loaded+=async (_,_)=>await ShelfCover(media,pic,version);
        }
        if(entry.Usage is {} used)
        {
            ShowUsedRange(picture,used,width,media.Duration);
            var flag=Put(picture,Tile(0x112A31,4));flag.Background=ColorOf(0x112A31,184);
            flag.Margin=new(2,2,2,6);flag.Padding=new(3,1,3,1);
            flag.HorizontalAlignment=HorizontalAlignment.Right;flag.VerticalAlignment=VerticalAlignment.Bottom;
            flag.Child=Copy(hidden?Ui("遮挡"):Ui("已用"),9,White,550);
        }
        if(media.Favorite)
        {
            var star=Put(picture,Tile(0x111720,4));
            star.Child=Symbol("\uE735",11,White);star.Padding=new(3);
            star.HorizontalAlignment=HorizontalAlignment.Right;star.VerticalAlignment=VerticalAlignment.Top;star.Margin=new(2);
        }
        IEnumerable<(string,Action)> Options()
        {
            if(!hidden)
            {
                yield return (Ui("预览与选段"),entry.Select);
                if(Ready)yield return (Ui("插到播放头"),()=>_=PlaceSource(ShelfSelection(media),_position));
                yield return (Ui("加到末尾"),entry.Add);
            }
            if(entry.Usage is {} used)yield return (Ui("定位到首个片段"),()=>LocateSource(used.First));
            yield return (media.Favorite?Ui("取消收藏"):Ui("收藏素材"),()=>_=EditShelfItem(media,false));
            yield return (Ui("重命名素材…"),()=>_=EditShelfItem(media,true));
        }
        tile.RightTapped+=(_,args)=>{args.Handled=true;Menu(key,Options());};
        key.CanDrag=!hidden;
        key.DragStarting+=(_,args)=>{
            if(!Ready||_dialog||Working){args.Cancel=true;return;}
            _dragSource=ShelfSelection(media);
            args.Data.SetText("BaiCut/selection");args.AllowedOperations=DataPackageOperation.Copy;
        };
        key.DropCompleted+=(_,_)=>_dragSource=null;
    }
}

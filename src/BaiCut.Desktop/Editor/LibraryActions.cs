using System.Diagnostics;
using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private void OpenLibraryEntry(ProjectEntry item, bool append=false)
    {
        if (_dialog || _loading) return;
        try
        {
            var path=AppStorage.RestorePath(item.Key);
            if(!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\",StringComparison.Ordinal) || !File.Exists(path))
            {
                Notify(Ui("原项目已移动或暂不可用。请用「打开项目」重新选择。"));return;
            }
            if(!append && string.Equals(_project,path,StringComparison.OrdinalIgnoreCase)){CloseCatalog();return;}
            _=ImportMany([path],append,append);
        }
        catch(Exception e){Notify(e.Message);}
    }

    private IEnumerable<(string Label,Action Run)> CatalogActions(string[] keys)
    {
        var set=keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var selected=_catalog.Entries.Where(e=>set.Contains(e.Key)).ToArray();
        if(selected.Length==0)yield break;
        if(selected.Length==1)
        {
            var item=selected[0];
            yield return (Ui("打开项目"),()=>OpenLibraryEntry(item));
            yield return (Ui("打开创作板"),async ()=>
            {
                if(!BoardStore.Project(item.Key)){Notify(Ui("原项目已移动或暂不可用。请用「打开项目」重新选择。"));return;}
                string file=AppStorage.RestorePath(item.Key);
                if(!BoardStore.Same(_project,file))await ImportMany([file],false);
                if(BoardStore.Same(_project,file))await OpenBoard();
            });
            if(Ready)yield return (Ui("追加到当前工程"),()=>OpenLibraryEntry(item,true));
            yield return (Ui("在资源管理器中显示"),()=>
            {
                try
                {
                    var dir=Path.GetDirectoryName(AppStorage.RestorePath(item.Key));
                    if(string.IsNullOrEmpty(dir) || !Directory.Exists(dir))throw new DirectoryNotFoundException(Ui("项目所在目录不可用。"));
                    Process.Start(new ProcessStartInfo(dir){UseShellExecute=true});
                }
                catch(Exception e){Notify(e.Message);}
            });
        }
        bool star=!selected.All(i=>i.Star);
        yield return (star?Ui("加入收藏"):Ui("取消收藏"),()=>ChangeCatalog(i=>i.Favorite(keys,star)));
        foreach(var folder in _catalog.Groups)
            yield return (Ui("移到「")+folder.Name+"」",()=>ChangeCatalog(i=>i.File(keys,folder.Id)));
        if(selected.Any(i=>i.Group!=null))yield return (Ui("移出文件夹"),()=>ChangeCatalog(i=>i.File(keys,null)));
        if(_catalogSelection.Count>0)yield return (Ui("取消选择"),()=>{_catalogSelection.Clear();DrawCatalog();});
        yield return (Ui("从项目库移除…"),()=>_=ConfirmRemoval(UiF($"从列表移除 {keys.Length} 个项目？"),i=>i.Forget(keys)));
    }

    private Task RemoveCatalogGroup(ProjectGroup g) =>
        ConfirmRemoval(Ui("移除文件夹？项目会保留在「全部项目」。"),i=>i.RemoveGroup(g.Id));

    private async Task ConfirmRemoval(string title, Action<ProjectIndex> change)
    {
        if(_dialog)return;
        _dialog=true;
        try
        {
            var dialog=new ContentDialog {XamlRoot=_root.XamlRoot,Title=title,
                Content=Ui("只更新列表，磁盘上的工程和原片都会保留。"),PrimaryButtonText=Ui("移除"),CloseButtonText=Ui("取消")};
            if(await dialog.ShowAsync()==ContentDialogResult.Primary)ChangeCatalog(change);
        }
        finally { _dialog=false; }
    }

    private async Task EditCatalogGroup(ProjectGroup? existing=null)
    {
        if(_dialog)return;
        _dialog=true;
        try
        {
            int tone=existing?.Tint??1, badge=existing?.Badge??0;
            var body=Rail(12,true);body.Width=340;
            var art=new Grid { Height=120 };
            body.Children.Add(art);
            var title=new TextBox {Text=existing?.Name??"",PlaceholderText=Ui("文件夹名称"),MaxLength=60};
            body.Children.Add(title);
            var colors=Matrix(Enumerable.Repeat(-1d,8).ToArray());
            var icons=Matrix(Enumerable.Repeat(-1d,8).ToArray());
            body.Children.Add(colors);body.Children.Add(icons);
            var error=Copy("",12,0xB94332);body.Children.Add(error);
            void Refresh()
            {
                art.Children.Clear();art.Children.Add(FolderArt(tone,badge));
                colors.Children.Clear();icons.Children.Clear();
                for(int i=0;i<8;i++)
                {
                    int n=i;
                    var dot=Tile(FolderTints[n].Main,13);
                    dot.Width=dot.Height=26;
                    if(n==tone) dot.Child=Symbol("\uE73E",13,0xFFFFFF);
                    Put(colors,ActionKey(dot,Ui("颜色 ")+(i+1),()=>{tone=n;Refresh();},36,34),i);
                    Put(icons,ActionKey(Symbol(FolderIcons[n],17,n==badge ? Blue:Sub),
                        Ui("贴纸 ")+(i+1),()=>{badge=n;Refresh();},35,34,n==badge ? Tint:Paper),i);
                }
            }
            Refresh();
            var dialog=new ContentDialog {XamlRoot=_root.XamlRoot,Title=existing==null?Ui("新建文件夹"):Ui("编辑文件夹"),
                Content=body,PrimaryButtonText=existing==null?Ui("创建"):Ui("保存"),CloseButtonText=Ui("取消"),DefaultButton=ContentDialogButton.Primary};
            dialog.PrimaryButtonClick+=(_,e)=>
            {
                if(string.IsNullOrWhiteSpace(title.Text)){error.Text=Ui("请填写文件夹名称。");e.Cancel=true;}
                else if(_catalog.Groups.Any(f=>f.Id!=existing?.Id && string.Equals(f.Name,title.Text.Trim(),StringComparison.OrdinalIgnoreCase)))
                {error.Text=Ui("已有同名文件夹。");e.Cancel=true;}
            };
            if(await dialog.ShowAsync()==ContentDialogResult.Primary)
            {
                var item=new ProjectGroup(existing?.Id??Guid.NewGuid(),title.Text.Trim(),tone,badge);
                ChangeCatalog(i=>i.PutGroup(item));
            }
        }
        finally { _dialog=false; }
    }

    private async Task NewCatalogProject(bool phone=false,bool append=false,IReadOnlyList<StorageFile>? selected=null,bool inset=false)
    {
        if(_dialog || _closed || _loading || _exportCancel!=null)return;
        if(inset && (!phone || !Ready || _take!=null || Working || _clipLocked ||
           Edit.Layers.Count>=2048 || Edit.Layers.Select(l=>l.MediaId).Distinct().Count()>=120))
        {Notify(Ui("请先解锁画面轨，确认当前工程可继续添加画中画。"));return;}
        var owner=_session;
        long at=_position;
        if(append && (_clipLocked || _cueLocked || Working))
        { Notify(Ui("请先结束助手操作并解锁画面轨与字幕轨。")); return; }
        _dialog=true;
        PausePlayback();
        string? result=null;
        try
        {
            if(selected==null)
            {
                var picker=new FileOpenPicker { SuggestedStartLocation=phone ? PickerLocationId.ComputerFolder : PickerLocationId.VideosLibrary };
                WinRT.Interop.InitializeWithWindow.Initialize(picker,_hwnd);
                foreach(string ext in Formats)picker.FileTypeFilter.Add(ext);
                if(inset)
                {
                    if(await picker.PickSingleFileAsync() is not {} single)return;
                    selected=[single];
                }
                else selected=await picker.PickMultipleFilesAsync();
            }
            if(selected==null || selected.Count==0 || _closed)return;
            if(selected.Count+(append?_assets.Count:0)>512){Notify(Ui("单个项目最多支持 512 个素材。"));return;}
            phone|=selected.Any(NeedsLocalCopy);
            if(phone && selected.Any(f=>!Formats.Contains(Path.GetExtension(f.Name),StringComparer.OrdinalIgnoreCase)))
            { Notify(Ui("手机导入只支持视频。请先把工程及相关素材复制到电脑。"));return; }
            string[] paths=selected.Select(f=>phone?f.Name:f.Path).ToArray();
            var body=Rail(12,true); body.Width=380;
            var title=new TextBox { Header=Ui("项目名称"),Text=SafeName(Path.GetFileNameWithoutExtension(paths[0])),MaxLength=85 };
            var target=Path.Combine(RecorderSettings.DefaultFolder(),Ui("项目"));
            var place=Copy(target,11.5,Sub);
            var summary=Copy(paths.Length==1 ? Path.GetFileName(paths[0]) : UiF($"已选 {paths.Length} 个视频"),12,Sub);
            var dialog=new ContentDialog {XamlRoot=_root.XamlRoot,Title=phone?Ui("从手机复制视频"):Ui("新建项目"),Content=body,
                PrimaryButtonText=inset?Ui("复制为画中画"):phone?(append?Ui("复制并追加"):Ui("复制并打开")):Ui("创建"),CloseButtonText=Ui("取消")};
            body.Children.Add(title);body.Children.Add(summary);body.Children.Add(Line());
            body.Children.Add(Word(Ui("选择存放位置"),Ui("创建全新的项目文件夹"),async ()=>
            {
                try
                {
                    var choose=new FolderPicker { SuggestedStartLocation=PickerLocationId.VideosLibrary };
                    WinRT.Interop.InitializeWithWindow.Initialize(choose,_hwnd); choose.FileTypeFilter.Add("*");
                    var chosen=await choose.PickSingleFolderAsync();
                    if(chosen==null)return;
                    if(!Path.IsPathFullyQualified(chosen.Path)){summary.Text=Ui("请在电脑上选择存放项目的文件夹。");return;}
                    target=chosen.Path;place.Text=target;
                }
                catch(Exception ex) {summary.Text=ex.Message;}
            },0,"\uE8B7",fill:Paper));
            body.Children.Add(place);
            body.Children.Add(Tip(phone
                ? Ui("仅复制所选视频，保留手机原片。完成前请保持连接并解锁手机。")+(inset?Ui("在播放头处添加画中画，默认静音，可手动打开或用原声对齐。"):append?Ui("复制后会追加到当前时间线。"):"")
                : Ui("将视频、指针轨迹和关联分轨复制到独立文件夹，原始素材会保留。")));
            if(await dialog.ShowAsync()!=ContentDialogResult.Primary)return;
            var status=Copy(phone?Ui("正在复制所选视频，请保持连接…"):Ui("正在读取视频…"),13);
            var progress=new ProgressBar {Minimum=0,Maximum=1,Height=5,IsIndeterminate=phone};
            var busy=Rail(14,true);busy.Children.Add(status);busy.Children.Add(progress);
            var copying=new ContentDialog {Title=Ui("正在创建项目"),XamlRoot=_root.XamlRoot,Content=busy,CloseButtonText=Ui("取消")};
            using var cancel=_exportCancel=new CancellationTokenSource();
            copying.CloseButtonClick+=(_,_)=>cancel.Cancel();
            var showing=copying.ShowAsync();
            try
            {
                var name=SafeName(title.Text);
                var report=new Progress<double>(v=>
                {
                    progress.IsIndeterminate=false;
                    progress.Value=v;
                    status.Text=phone?UiF($"已复制    {Math.Round(v*paths.Length)} / {paths.Length}"):UiF($"复制素材    {v:P0}");
                });
                (string Manifest,long Length) output;
                if(phone)
                {
                    var copy=await CopyPhoneProject(name,selected,target,report,cancel.Token);
                    output=(copy.Manifest,copy.Length);
                    result=inset?copy.First:copy.Manifest;
                }
                else
                {
                    output=await CreateLibraryProject(name,paths,target,report,cancel.Token);
                    result=output.Manifest;
                }
                if(Program.EditorCheck==null)
                {
                    var group=_selectedCatalogFolder;
                    var now=DateTime.UtcNow.Ticks;
                    WriteIndex(index=>index.Remember(new(AppStorage.StorePath(output.Manifest),name,null,now,now,
                        output.Length,paths.Length,[],Group:index.Groups.Any(g=>g.Id==group)?group:null)));
                }
            }
            finally {copying.Hide();await showing;}
        }
        catch(OperationCanceledException){Notify(Ui("已取消创建。"));}
        catch(Exception e){Notify(Ui("创建项目时遇到问题。")+e.Message);}
        finally{_dialog=false;_exportCancel=null;}
        if(result==null || _closed)return;
        if(!inset){await ImportMany([result],append,appendProject:append);return;}
        if(!Ready || _session!=owner || _clipLocked || Working){Notify(Ui("工程已变化。手机副本已保存在项目库。"));return;}
        _dialog=true;
        try
        {
            await AddLayer(result,LayerType.Video,at,muted:true);
            Notify(Ui("已添加静音画中画。右键视频可按声音对齐。"));
        }
        catch(Exception e){Notify(Ui("视频副本已保存。添加画中画失败。")+e.Message);}
        finally{_dialog=false;}
    }

    private static async Task<(string Manifest,long Length)> CreateLibraryProject(
        string name,string[] paths,string target,IProgress<double>? progress,CancellationToken token)
    {
        var files=new List<FileRef>();
        var clips=new List<EditClip>();
        foreach(var path in paths)
        {
            token.ThrowIfCancellationRequested();
            var file=await VideoAsset.Load(path);
            files.Add(new(file.Id,path,file.Duration,file.Pointer?.HasPath==true));
            clips.Add(new EditClip(Guid.NewGuid(),file.Id,0,file.Duration){Pointer=file.Pointer?.Default});
        }
        var project=new ProjectFile(6,name,files.ToArray(),clips.ToArray(),default,[],0,0);
        return (await CopyProject(project,target,progress,token),clips.Sum(c=>c.Length));
    }
}

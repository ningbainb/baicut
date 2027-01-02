using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private ProjectSetup? _projectSetup;
    private bool EmptyProject=>_session==null&&_project!=null&&_projectSetup!=null;
    private TextBlock? _dropTitle,_dropInfo;
    private int OutputRate=>_projectSetup?.FrameRate??(_exportRate==0?
        (_assets.Values.FirstOrDefault()?.Fps>40?60:30):_exportRate==1?30:60);

    private void RefreshWelcome()
    {
        if(_dropTitle==null||_dropInfo==null||_session!=null)return;
        _dropTitle.Text=EmptyProject?Ui("拖入图片或视频开始剪辑"):Ui("拖入视频或图片开始剪辑");
        _dropInfo.Text=EmptyProject&&_projectSetup is {} opt?
            UiF($"{Ratios[opt.Aspect]}   ·   {opt.FrameRate} fps   ·   空项目已保存"):Ui("打开文件，或继续上次保存的工程");
    }

    private static Task<string> CreateBlankFile(string title,string parent,ProjectSetup setup,CancellationToken token)
    {
        setup.Validate();
        var project=new ProjectFile(17,SafeName(title),[],[],new(setup.Aspect,0,0){RatioWidth=setup.Width,RatioHeight=setup.Height},[],0,0){Setup=setup};
        return PublishProject(parent,project.Name,_=>Task.FromResult(EncodeProject(project)),token);
    }

    // Used by both Ctrl+N and the locally approved agent action. No overwrites.
    private async Task<string?> CreateBlank(string? suggested=null,ProjectSetup? requested=null)
    {
        if(_dialog||_closed||_loading||Working||_take!=null||_exportCancel!=null)return null;
        PausePlayback();
        _dialog=true;
        string? project=null;
        bool choose=false;
        try
        {
            var settings=requested??new ProjectSetup(1,_exportRate==2?60:30);
            settings.Validate();
            var body=Rail(10,true);body.Width=383;
            var title=InlineText(SafeName(suggested??Ui("未命名项目 ")+DateTime.Now.ToString("MMdd-HHmm")),Ui("项目名称"));
            title.Header=Ui("项目名称");title.MaxLength=85;
            body.Children.Add(title);
            var pair=Matrix([-1,10,-1]);
            var ratio=Put(pair,SelectBox(Ui("画布比例"),Ratios,settings.Aspect));
            var rate=Put(pair,SelectBox(Ui("帧率"),["30 fps","60 fps"],settings.FrameRate==60?1:0),2);
            body.Children.Add(pair);
            var custom=Matrix([-1,12,-1]);
            var width=Put(custom,InlineText((settings.Width>0?settings.Width:16).ToString(),Ui("比例宽度")));
            var height=Put(custom,InlineText((settings.Height>0?settings.Height:9).ToString(),Ui("比例高度")),2);
            width.Header=Ui("比例宽度");height.Header=Ui("比例高度");body.Children.Add(custom);
            void UpdateRatio()=>custom.Visibility=ratio.SelectedIndex==8?Visibility.Visible:Visibility.Collapsed;
            ratio.SelectionChanged+=(_,_)=>UpdateRatio();UpdateRatio();
            string destination=Path.Combine(RecorderSettings.DefaultFolder(),Ui("项目"));
            var folder=Copy(destination,11.5,Sub);
            var location=Matrix([-1,72]);Put(location,folder);
            var select=Put(location,Word(Ui("更改位置"),Ui("为新项目选择文件夹"),async ()=>
            {
                try
                {
                    var picker=new FolderPicker{SuggestedStartLocation=PickerLocationId.VideosLibrary};
                    picker.FileTypeFilter.Add("*");WinRT.Interop.InitializeWithWindow.Initialize(picker,_hwnd);
                    if(await picker.PickSingleFolderAsync() is {} f)folder.Text=destination=f.Path;
                }
                catch(Exception ex){Notify(ex.Message);}
            },0,height:26,fill:Well),1);
            body.Children.Add(location);
            body.Children.Add(Tip(Ui("创建独立项目文件夹。视频引用本机原片，图片会生成 4 秒静帧片段。可随时收集工程和素材。")));
            var dialog=new ContentDialog{Title=Ui("新建项目"),XamlRoot=_root.XamlRoot,Content=body,
                PrimaryButtonText=Ui("创建空项目"),SecondaryButtonText=Ui("创建并添加素材"),CloseButtonText=Ui("取消"),
                DefaultButton=ContentDialogButton.Primary};
            var result=await dialog.ShowAsync();
            if(result==ContentDialogResult.None)return null;
            choose=result==ContentDialogResult.Secondary;
            var setup=new ProjectSetup(ratio.SelectedIndex,rate.SelectedIndex==1?60:30);
            if(setup.Aspect==8)
            {
                if(!int.TryParse(width.Text,out var x)||!int.TryParse(height.Text,out var y))throw new InvalidDataException(Ui("请输入整数比例。"));
                setup=setup with{Width=x,Height=y};
            }
            project=await CreateBlankFile(title.Text,destination,setup,CancellationToken.None);
            RegisterBlank(project,SafeName(title.Text));
        }
        catch(Exception ex){Notify(Ui("无法创建项目。")+ex.Message);return null;}
        finally{_dialog=false;}
        if(project==null||_closed)return null;
        await ImportMany([project],false);
        if(choose&&EmptyProject&&_project==project)await ChooseFiles(true);
        return project;
    }

    private void RegisterBlank(string path,string name)
    {
        if(Program.EditorCheck!=null)return;
        try
        {
            var group=_selectedCatalogFolder;long now=DateTime.UtcNow.Ticks;
            WriteIndex(index=>index.Remember(new(AppStorage.StorePath(path),name,null,now,
                File.GetLastWriteTimeUtc(path).Ticks,0,0,[],Group:index.Groups.Any(g=>g.Id==group)?group:null)));
        }
        catch(Exception ex){Notify(Ui("已保存空项目，项目库索引更新失败。")+ex.Message);}
    }

    private void OpenBlank(ProjectFile file,FileInfo info)
    {
        if(file.Setup is not {} setup||file.Canvas.Aspect!=setup.Aspect||file.Marks.Length>0||
            file.Library is {Length:>0}||file.Layers is {Length:>0}||file.Dialogue is {Length:>0})
            throw new InvalidDataException(Ui("空项目格式无效。"));
        setup.Validate();
        ++_revision;ReleasePlayer();ResetThumbnails();StopRender();ClearPoster();
        _session=null;_savedState=null;_metadataChange=false;_position=0;
        _assets.Clear();_tracks.Clear();_paths.Clear();_clicks.Clear();_importedMedia.Clear();
        _compareOriginal=false;_compareBadge.Visibility=Visibility.Collapsed;
        _chosenLayer=null;_cueId=null;_clipboardClip=null;_opening=false;
        _folder=info.DirectoryName!;_project=info.FullName;_name=file.Name;_schema=file.Schema;
        _lastWrite=info.LastWriteTimeUtc;_projectSetup=setup;
        _shelf=Inspector.Library;_tab=Inspector.Canvas;_browseCards=false;
        _autoSaved=false;_zoom.Value=1;_restoreSource=null;
        ResetConversation();RegisterBlank(_project,_name);SaveRecent(_project);
    }
}

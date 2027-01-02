using BaiCut.Intelligence;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private sealed partial class CreationBoard
    {
        private async Task Exchange()
        {
            if(!Alive||Busy||!e.Ready||e._dialog)return;
            if(_audition!=null&&!await ResolveAudition(true))return;
            e.PausePlayback();PausePart();
            try
            {
                var edit=e.Edit;
                var panel=Rail(9,true);panel.Width=389;
                panel.Children.Add(Copy(e._name+"   ·   "+Version,15,Text,640));
                panel.Children.Add(Copy(UiF($"{edit.Clips.Count} 个剪辑片段   ·   {Stamp(edit.Duration)}"),12,Sub));
                var quality=SelectBox(Ui("画面质量"),["720p","1080p","1440p","2160p"],1);
                panel.Children.Add(quality);
                panel.Children.Add(Tip(Ui("仅打包当前成片和剪点。原声、字幕、画中画和特效合成进成片，转入其他软件后不能分别调整。不会附带原片或未采用的备选。")));
                panel.Children.Add(Tip(Ui("可在剪映专业版首页的「…」选择「导入外部剪映草稿」。若本机没有此入口，仍可保留通用 OTIOZ 文件。")));
                var choice=await Panel(Ui("交接剪辑  ·  OTIOZ"),panel,Ui("只保存交换包"),Ui("保存并打开剪映"));
                if(choice==ContentDialogResult.None)return;
                var picker=new FolderPicker{SuggestedStartLocation=PickerLocationId.VideosLibrary};
                WinRT.Interop.InitializeWithWindow.Initialize(picker,e._hwnd);picker.FileTypeFilter.Add("*");
                e._dialog=true;
                string? folder;
                try{folder=(await picker.PickSingleFolderAsync())?.Path;}finally{e._dialog=false;}
                if(folder==null||!Alive||edit!=e.Edit)return;
                int resolution=new[]{720,1080,1440,2160}[quality.SelectedIndex];
                string output=Path.Combine(folder,$"{SafeName(e._name)}-{DateTime.Now:yyyyMMdd-HHmmss}.otioz");
                await Work(Ui("正在本机打包剪辑"),async token=>
                {
                    string scratch=Path.Combine(folder,".baicut-"+Guid.NewGuid().ToString("N"));
                    string? movie=null;
                    try
                    {
                        movie=await EditorMedia.Export(edit,e._assets,resolution,e.OutputRate,scratch,"program",null,token,e._tracks,
                            beforeEncoding:async ()=>{while(EditorMedia.RecordingActive)await Task.Delay(500,token);});
                        await StoryExchange.Bundle(edit,e._name,EditorMedia.Size(edit,e._assets,resolution),e.OutputRate,movie,output,token);
                        return true;
                    }
                    finally
                    {
                        if(movie!=null&&string.Equals(Path.GetDirectoryName(movie),scratch,StringComparison.OrdinalIgnoreCase)&&File.Exists(movie))File.Delete(movie);
                        try{Directory.Delete(scratch,false);}catch(IOException){}
                    }
                });
                bool handed=false;
                if(choice==ContentDialogResult.Secondary)
                {
                    try{handed=await Windows.System.Launcher.LaunchUriAsync(StoryExchange.Handoff(output));}
                    catch(Exception){/* The package remains available for manual import. */}
                }
                e.Notify((handed?Ui("已请求剪映打开。"):Ui("已保存 OTIOZ。"))+" "+output);
            }
            catch(OperationCanceledException){e.Notify(Ui("已取消交接。"));}
            catch(Exception ex){e.Notify(Ui("无法打包。")+ex.Message);}
        }
    }
}

using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;

namespace BaiCut.Desktop;

internal sealed partial class RecorderWindow
{
    private bool _applePage;
    private string? _receiver;
    private string? _appleHint;
    private CancellationTokenSource? _airTask;
    private TextBlock? _airStatus;
    private void LeaveApple()
    {
        _applePage=false;_airTask?.Cancel();_airTask=null;
        _appleHint=null;_airStatus=null;
    }

    private void ShowApple()
    {
        if(_folderOpen||_closing||!_phone||Phase!=RecorderPhase.Picking)return;
        ++_phoneScan;_awaitingCast=false;
        CancelUsb();LeaveApple();_applePage=true;_phoneDevices=false;_mirror=null;
        try{_receiver=Program.Inspect!=null?null:AirPlayPackage.Locate(_settings.AirPlayTool);}
        catch(Exception){_receiver=null;}
        LoadMirrors();Render(false);
    }

    private async void ChooseReceiver()
    {
        if(Program.Inspect!=null||_folderOpen||_airTask!=null||_closing||!_applePage)return;
        _folderOpen=true;
        try
        {
            var picker=new FileOpenPicker{CommitButtonText=Ui("选择接收器")};picker.FileTypeFilter.Add(".exe");
            WinRT.Interop.InitializeWithWindow.Initialize(picker,_hwnd);
            var file=await picker.PickSingleFileAsync();
            if(file==null||_closing||!_applePage)return;
            if(!AirPlayPackage.Known(file.Path))throw new InvalidDataException();
            _receiver=file.Path;_settings.AirPlayTool=AppStorage.StorePath(file.Path);_settings.Save();
            _appleHint=Ui("已选择本机接收器。仅启动你信任的软件。");
        }
        catch(Exception){_appleHint=Ui("请选择 UxPlay、AirServer 或 Reflector 4。");}
        finally{_folderOpen=false;if(!_closing&&_applePage)Render(false);}
    }

    private async void ReceiverAction()
    {
        if(Program.Inspect!=null||_closing||!_applePage||_airTask!=null)return;
        using var stop=_airTask=new CancellationTokenSource();
        var token=stop.Token;
        bool download=_receiver==null;
        _awaitingCast=true;_appleHint=download?Ui("从 GitHub 获取接收器…"):Ui("正在检查接收器…");Render(false);
        try
        {
            if(download)
            {
                var progress=new Progress<int>(pc=>
                {
                    if(!token.IsCancellationRequested&&_airTask==stop&&_airStatus!=null)
                        _airStatus.Text=pc==100?Ui("正在校验和解压…"):UiF($"下载中    {pc}%");
                });
                var path=await Task.Run(()=>AirPlayPackage.Download(progress,token),token);
                token.ThrowIfCancellationRequested();
                _receiver=path;_settings.AirPlayTool=null;_settings.Save();
                _appleHint=Ui("组件已校验。请阅读下方说明后再启动。");
            }
            else
            {
                string path=_receiver!;
                await Task.Run(()=>AirPlayPackage.Launch(path,token),token);
                token.ThrowIfCancellationRequested();
                _appleHint=Ui("请在手机「控制中心」选择「屏幕镜像」。");Render(false);
                for(int k=0;k<40;k++)
                {
                    await Task.Delay(1500,token);
                    if(_closing||!_applePage||_sheet!=Sheet.Sources||_mirror!=null)return;
                    LoadMirrors();
                    if(_choices.Any(x=>_mirrorKinds.GetValueOrDefault(x.ProcessId)=="AirPlay"))
                    {_appleHint=Ui("已发现画面。点选窗口取景。");return;}
                }
                _appleHint=Ui("未发现投屏，请检查同一局域网及接收器状态。");
            }
        }
        catch(OperationCanceledException){if(!token.IsCancellationRequested)_appleHint=Ui("等待超时，请重试。");}
        catch(Exception e){if(!token.IsCancellationRequested)_appleHint=e is InvalidDataException?e.Message:Ui("无法完成操作，可改选已有接收器。");}
        finally
        {
            if(_airTask==stop)
            {
                _airTask=null;_awaitingCast=false;
                if(!_closing&&_sheet==Sheet.Sources&&_applePage)Render(false);
            }
        }
    }

    private Canvas AppleSources()
    {
        var options=_choices.Where(w=>_mirrorKinds.GetValueOrDefault(w.ProcessId)=="AirPlay").ToArray();
        int height=Math.Min(3,options.Length)*45;
        var card=Row(358,395+height);
        TitleRow(card,Ui("手机联动"),Dismiss);PhoneTabs(card);
        Place(card,Box(39,39,11,Wash),20,108).Child=Center(Icon("phone",Accent,21),39,39);
        Place(card,TextSlot(Ui("iPhone 与 iPad"),180,23,14,TextInk,650),69,105);
        Place(card,TextSlot(Ui("AirPlay  ·  无线镜像"),180,20,11.4,Secondary),69,129);
        Place(card,Key(Label(Ui("刷新"),12,Accent,610),66,29,Ui("刷新已连接的镜像"),ShowApple,Wash,Well),272,113);
        for(int i=0;i<Math.Min(3,options.Length);i++)
        {
            var choice=options[i];var line=Row(318,41);
            Place(line,TextSlot(choice.Name,261,38,12.5,TextInk,600),10,1);
            Place(line,Icon("arrow",Secondary,14),291,13);
            Place(card,Key(line,318,41,Ui("预览 ")+choice.Name,()=>
            {
                ++_phoneScan;_awaitingCast=false;LeaveApple();_mirror=choice;_phoneAudio=false;Render(false);
            },Well),20,155+i*45);
        }
        int start=155+height;
        var detail=TextSlot(_appleHint??(_receiver==null?Ui("可使用现有镜像，或按需下载独立接收器。"):Ui("将启动 ")+Path.GetFileName(_receiver)),318,24,11.8,Secondary);
        _airStatus=(TextBlock)detail.Children[0];_airStatus.TextTrimming=TextTrimming.CharacterEllipsis;
        Place(card,detail,20,start);
        bool active=_airTask!=null;
        string label=active?Ui("取消等待"):_receiver==null?Ui("获取接收器  ·  108 MiB"):Ui("启动 AirPlay 接收器");
        var action=Place(card,Key(Label(label,12,Inverse,610),212,34,label,()=>
        {
            if(_airTask!=null){_airTask.Cancel();_appleHint=Ui("已取消等待。");return;}
            ReceiverAction();
        },Accent,Ink(0x2257B6),9,false),20,start+32);
        ToolTipService.SetToolTip(action,_receiver??"GitHub · leapbtw/uxplay-windows 2.0.0.1736");
        Place(card,Key(Label(Ui("选择本机"),12,TextInk,580),96,34,Ui("选择已有接收器"),ChooseReceiver,Well),242,start+32).IsEnabled=!active;
        Divider(card,start+79);
        void Note(string text,int offset)=>Place(card,TextSlot(text,320,23,11.6,Secondary,470),20,start+offset);
        Note(Ui("1   电脑与设备连接同一可信网络，启动接收器。"),88);
        Note(Ui("2   屏幕镜像选择 uxplay-windows 或已配置的名称。"),112);
        Note(Ui("3   点选上方窗口，确认取景后再开始录制。"),136);
        Note(Ui("接收器独立运行，首次启动可能提示安装 Bonjour。"),160);
        Note(Ui("结束后请从系统托盘退出。也可使用有线采集卡。"),184);
        Place(card,Key(Label(Ui("接收器来源与说明 ↗"),11.5,Accent,580),146,22,Ui("查看 UxPlay Windows 的发布页"),async ()=>
        {
            if(Program.Inspect!=null)return;
            try{await Windows.System.Launcher.LaunchUriAsync(new Uri("https://github.com/leapbtw/uxplay-windows/releases/tag/2.0.0.1736"));}
            catch(Exception){Toast(Ui("无法打开发布页。"));}
        }),12,start+208);
        return card;
    }
}

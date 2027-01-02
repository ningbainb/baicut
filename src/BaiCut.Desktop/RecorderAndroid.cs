using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;

namespace BaiCut.Desktop;

internal sealed partial class RecorderWindow
{
    private bool _usbPage;
    private CancellationTokenSource? _usbOperation;
    private string? _usbTool;
    private string _usbMessage="";
    private TextBlock? _usbDetail;
    private PhoneInput.Android[] _usbChoices=[];
    private SourceChoice? _silentUsb;
    private bool UsbBusy=>_usbOperation!=null;
    private bool SilentMirror=>_mirror is {} current && _silentUsb is {} silent &&
        current.ProcessId==silent.ProcessId && current.Handle==silent.Handle;

    private void CancelUsb()
    {
        _usbOperation?.Cancel();_usbOperation=null;
        _usbDetail=null;_usbPage=false;_usbChoices=[];_usbMessage="";
    }

    private async void RunUsb(string message,Func<CancellationToken,Task> run)
    {
        if(UsbBusy || !_usbPage || _closing || !_phone || _sheet!=Sheet.Sources)return;
        using var stop=new CancellationTokenSource();
        _usbOperation=stop;_usbMessage=message;
        _usbChoices=[];
        Render(false);
        try{await run(stop.Token);}
        catch(OperationCanceledException){if(!stop.IsCancellationRequested)_usbMessage=Ui("连接超时，请检查数据线和手机授权。");}
        catch(Exception e)
        {
            if(!stop.IsCancellationRequested)_usbMessage=e switch
            {
                HttpRequestException=>Ui("下载未完成。可重试或选择已有的 scrcpy.exe。"),
                InvalidDataException or InvalidOperationException or TimeoutException=>e.Message,
                _=>Ui("连接未完成，请检查本地组件、权限和数据线。")
            };
        }
        finally
        {
            if(_usbOperation==stop)
            {
                _usbOperation=null;
                if(!_closing && _phone && _sheet==Sheet.Sources)Render(false);
            }
        }
    }

    private void ShowUsb()
    {
        if(_folderOpen || _closing || !_phone || Phase!=RecorderPhase.Picking)return;
        ++_phoneScan;_awaitingCast=false;
        CancelUsb();LeaveApple();
        _mirror=null;_phoneDevices=false;_usbPage=true;_usbTool=null;
        RunUsb(Ui("正在查找本机投屏工具…"),async token=>
        {
            var path=Program.Inspect!=null?Ui("演示组件  ·  不连接设备"):
                await Task.Run(()=>AndroidMirror.Find(_settings.AndroidTool),token);
            token.ThrowIfCancellationRequested();
            _usbTool=path;
            _usbMessage=path==null?Ui("首次使用可获取官方组件，或选本机工具。"):Ui("已找到投屏工具。确认来源后再连接。");
        });
    }

    private void DownloadUsb()
    {
        if(Program.Inspect!=null)return;
        RunUsb(Ui("正在从 GitHub 获取 scrcpy 5.2…"),async token=>
        {
            var progress=new Progress<int>(pc=>
            {
                if(!token.IsCancellationRequested && UsbBusy && _usbDetail!=null)
                    _usbDetail.Text=pc==100?Ui("正在校验安卓组件…"):UiF($"正在下载官方组件    {pc}%");
            });
            string path=await Task.Run(()=>AndroidPackage.DownloadAsync(progress,token),token);
            token.ThrowIfCancellationRequested();
            _usbTool=path;_settings.AndroidTool=null;_settings.Save();
            _usbMessage=Ui("官方组件校验通过。连接前请解锁手机。");
        });
    }

    private async void ChooseUsb()
    {
        if(Program.Inspect!=null || UsbBusy || _folderOpen || _closing || !_usbPage)return;
        _folderOpen=true;
        int version=_phoneScan;
        try
        {
            var picker=new FileOpenPicker {CommitButtonText=Ui("使用此工具")};
            picker.FileTypeFilter.Add(".exe");
            WinRT.Interop.InitializeWithWindow.Initialize(picker,_hwnd);
            var file=await picker.PickSingleFileAsync();
            if(file==null || version!=_phoneScan || !_usbPage || _closing)return;
            if(!AndroidMirror.Complete(file.Path))
                throw new InvalidDataException(Ui("请选择包含 adb 和 scrcpy-server 的 scrcpy.exe。"));
            _usbTool=file.Path;
            _settings.AndroidTool=AppStorage.StorePath(file.Path);
            _settings.Save();
            _usbChoices=[];
            _usbMessage=Ui("工具已选择，点击连接将启动 ADB。");
        }
        catch(Exception){_usbMessage=Ui("请选择官方完整目录内的 scrcpy.exe。");}
        finally{_folderOpen=false;if(!_closing && _usbPage)Render(false);}
    }

    private void DetectUsb(PhoneInput.Android? chosen=null)
    {
        if(_usbTool is not {} path)return;
        RunUsb(Ui("正在检测 USB 设备，请留意手机上的授权提示…"),async token=>
        {
            SourceChoice? window;
            if(Program.Inspect is {} folder)
            {
                // A diagnostic can use only the explicitly designated test pattern.
                if(Program.FixturePid==0)return;
#if BAICUT_DIAGNOSTICS
                if(File.Exists(Path.Combine(folder,"scrcpy.zip")))await CheckUsbArchive(folder,token);
#endif
                window=Native.ListWindows().FirstOrDefault(IsFixture);
            }
            else
            {
                var all=await Task.Run(()=>AndroidMirror.Detect(path,token),token);
                token.ThrowIfCancellationRequested();
                var selected=chosen==null ? all.Length==1?all[0]:null :
                    all.FirstOrDefault(s=>s.Serial==chosen.Serial);
                if(selected?.Ready!=true)
                {
                    _usbChoices=all;
                    _usbMessage=all.Length==0?Ui("未检测到手机。请使用数据线，检查 USB 驱动。"):
                        all.Length>1?Ui("请选择要投屏的手机。"):Ui("请在手机上确认 USB 调试授权，然后重新检测。");
                    return;
                }
                if(_usbDetail!=null)_usbDetail.Text=Ui("正在启动只读投屏…");
                bool audio=_phoneAudio;
                int fps=_settings.Fps;
                window=await Task.Run(()=>AndroidMirror.Connect(path,selected.Serial,audio,fps,token),token);
                token.ThrowIfCancellationRequested();
                if(!audio)_silentUsb=window;
            }
            token.ThrowIfCancellationRequested();
            if(window==null || !Native.StillWindow(window))throw new InvalidOperationException(Ui("请还原投屏窗口再取景。"));
            _usbPage=false;_usbChoices=[];_mirror=window;
        });
    }

    private void PhoneTabs(Canvas card)
    {
        Segment(card,56,"",20,[Ui("安卓 USB"),"iPhone / iPad",Ui("投屏窗口"),Ui("采集设备")],_usbPage?0:_applePage?1:_phoneDevices?3:2,
            n=>
            {
                if(n==0){if(!_usbPage)ShowUsb();return;}
                if(n==1){if(!_applePage)ShowApple();return;}
                if(_usbPage||_applePage||(n==3)!=_phoneDevices)ScanPhone(n==3);
            });
    }

#if BAICUT_DIAGNOSTICS
    private static async Task CheckUsbArchive(string folder,CancellationToken token)
    {
        await using var input=File.OpenRead(Path.Combine(folder,"scrcpy.zip"));
        var tool=await AndroidPackage.InstallAsync(input,folder,token);
        if(!AndroidMirror.Complete(tool))throw new InvalidDataException("Incomplete receiver");
        try
        {
            using var bad=new MemoryStream([0,1,2]);
            await AndroidPackage.InstallAsync(bad,folder,token);
            throw new InvalidOperationException("Invalid archive accepted");
        }
        catch(InvalidDataException){}
        await AndroidPackage.VerifyAsync(Path.GetDirectoryName(tool)!,token);
        Program.Trace("USB release and rejection verified without running device tools");
    }
#endif

    private Canvas AndroidSources()
    {
        int h=Math.Min(_usbChoices.Length,3)*42;
        var card=Row(358,381+h);
        TitleRow(card,Ui("手机联动"),Dismiss);PhoneTabs(card);
        bool official=_usbTool==AndroidPackage.Installed;
        Place(card,Box(38,38,12,Wash),20,108).Child=Center(Icon("phone",Accent,20),38,38);
        Place(card,TextSlot(Ui("安卓有线投屏"),188,22,14,TextInk,650),69,105);
        Place(card,TextSlot(_usbTool==null?Ui("官方 scrcpy 5.2  ·  约 11 MiB"):
            official?Ui("官方 scrcpy 5.2  ·  USB"):Ui("本机 scrcpy  ·  USB"),194,18,11.6,Secondary),69,129);
        Place(card,Key(Label(Ui("选择工具"),12,Accent,600),79,29,Ui("选择本机 scrcpy.exe"),ChooseUsb,Wash,Well,9,false),259,113).IsEnabled=!UsbBusy;
        var detail=TextSlot(_usbMessage,316,24,12,Secondary);
        Place(card,detail,21,152);
        _usbDetail=(TextBlock)detail.Children[0];
        if(_usbTool!=null)
        {
            var location=TextSlot(_usbTool,314,21,11,Muted);
            var label=(TextBlock)location.Children[0];
            label.TextTrimming=TextTrimming.CharacterEllipsis;
            var path=Place(card,Key(location,318,21,Ui("更换工具 · ")+_usbTool,ChooseUsb),20,177);
            ToolTipService.SetToolTip(path,_usbTool);
        }
        else Place(card,TextSlot(Ui("下载自 GitHub  ·  Genymobile/scrcpy"),318,21,11,Muted),21,177);
        if(h>0)
        {
            var rows=new StackPanel();
            int index=0;
            foreach(var item in _usbChoices)
            {
                bool ready=item.Ready;
                string state=ready?Ui("连接"):item.State=="offline"?Ui("离线 · 请重连"):Ui("等待授权");
                var line=Row(302,40);
                Place(line,TextSlot($"{++index}   {item.Model}",192,40,12.5,TextInk,580),8,0);
                Place(line,TextSlot(state,100,40,12,ready?Accent:Secondary,540,HorizontalAlignment.Right),194,0);
                var b=Key(line,304,41,item.Model+" · "+state,()=>DetectUsb(item));
                b.IsEnabled=ready;
                rows.Children.Add(b);
            }
            Place(card,new ScrollViewer{Width=322,Height=h,Content=rows,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto},16,200);
        }
        Divider(card,203+h);
        Place(card,TextSlot(Ui("转发并录制手机声音"),254,30,12.5,TextInk,570),20,211+h);
        PlaceSwitch(card,Toggle(Ui("USB 转发并录制手机声音"),_phoneAudio,()=>{_phoneAudio=!_phoneAudio;Render(false);}),211+h,30).IsEnabled=!UsbBusy;
        Place(card,TextSlot(_phoneAudio?Ui("需系统支持，手机扬声器可能静音。"):Ui("不控制手机，不自动开始录制。"),318,20,11.6,Secondary),20,243+h);
        Place(card,TextSlot(Ui("用数据线连接，在手机上打开 USB 调试。"),318,21,11.8,Secondary),20,269+h);
        Place(card,TextSlot(Ui("仅向可信电脑授权，连接后先检查取景。"),318,21,11.8,Secondary),20,291+h);
        string action=UsbBusy?Ui("取消"):_usbTool==null?Ui("下载并校验官方组件"):_usbChoices.Length>0?Ui("重新检测设备"):Ui("连接安卓手机");
        Place(card,Key(Label(action,13,Inverse,620),318,39,action,()=>
        {
            if(UsbBusy){CancelUsb();_usbPage=true;_usbMessage=Ui("操作已取消。");Render(false);}
            else if(_usbTool==null)DownloadUsb();
            else DetectUsb();
        },Accent,Ink(0x2257B6),11,false),20,323+h);
        return card;
    }
}

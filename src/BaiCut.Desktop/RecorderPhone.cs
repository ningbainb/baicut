using System.Diagnostics;
using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Devices.Enumeration;
using Windows.System;

namespace BaiCut.Desktop;

internal sealed partial class RecorderWindow
{
    private bool _phone, _phoneAudio, _showAllMirrors, _phoneDevices, _detectingPhone;
    private int _phoneScan;
    private bool _awaitingCast;
    private long _nextPhoneUpdate;
    private SourceChoice? _mirror;
    private MirrorThumbnail? _thumbnail;
    private Border? _viewfinder;
    private Button? _phoneStart;
    private TextBlock? _phoneStatus;
    private (string Id,string Name)[] _receivers=[];
    private readonly Dictionary<uint,string> _mirrorKinds=[];
    private bool KeyboardHints=>!_phone && (_settings.KeyboardHints||_settings.TypingHints);

    private void ClearPhonePreview()
    {
        _thumbnail?.Dispose();
        _thumbnail=null;
        _viewfinder=null;
        _phoneStart=null;
        _phoneStatus=null;
    }

    private void PhoneEntrance()
    {
        if(_launchingStudio || Phase is not (RecorderPhase.Idle or RecorderPhase.Picking))return;
        if(Phase==RecorderPhase.Picking)_flow.Cancel();
        _phone=true;
        _studioMode=0;
        _microphone=_camera=_phoneAudio=false;
        _sheet=Sheet.None;
        Pick();
    }

    private void ResetPhone()
    {
        ++_phoneScan;
        _awaitingCast=false;CancelUsb();LeaveApple();
        ClearPhonePreview();
        _showAllMirrors=_phoneDevices=_detectingPhone=false;
        _mirror=null;
        _receivers=[];
        _mirrorKinds.Clear();
    }

    private void LoadMirrors()
    {
        _mirrorKinds.Clear();
        if(Program.Inspect!=null)
        {
            _choices=Program.FixturePid!=0 ? Native.ListWindows().Where(IsFixture).ToList() :
                [new(0,101,false,Ui("Android · 演示"),"1080 × 2400"),new(0,102,false,Ui("iPhone · 演示"),"1170 × 2532")];
            foreach(var window in _choices)_mirrorKinds[window.ProcessId]=window.ProcessId==102?"AirPlay":"手机连接";
            return;
        }
        var windows=new List<SourceChoice>();
        var processes=new Dictionary<uint,string>();
        foreach(var item in Native.ListWindows())
        {
            string kind="";
            try
            {
                if(!processes.TryGetValue(item.ProcessId,out var name))
                {
                    using var process=Process.GetProcessById((int)item.ProcessId);
                    processes[item.ProcessId]=name=process.ProcessName;
                }
                kind=PhoneInput.Receiver(name)??"";
                // A receiver may own a settings panel and a mirror surface at once.
                if(kind=="AirPlay"&&!PhoneInput.AppleMirror(name,item.Name))continue;
            }
            catch (Exception e) when(e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) {}
            _mirrorKinds[item.ProcessId]=kind;
            windows.Add(item);
        }
        _choices=windows.OrderBy(c=>_mirrorKinds[c.ProcessId] switch
        {
            "安卓 USB"=>0,"手机连接" or "无线显示器"=>1,""=>3,_=>2
        }).ToList();
    }

    private async void ScanPhone(bool devices,bool initial=false)
    {
        CancelUsb();LeaveApple();_awaitingCast=false;
        _mirror=null;
        _phoneDevices=devices;
        int version=++_phoneScan;
        _receivers=[];
        _detectingPhone=devices;
        if(!devices)
        {
            LoadMirrors();
            if(initial && _mirrorKinds.Values.All(string.IsNullOrEmpty)){ShowUsb();return;}
            Render(false);return;
        }
        Render(false);
        try
        {
            // Device discovery alone never requests a camera stream.
            var inputs=Program.Inspect!=null ? new[]{("demo",Ui("USB 视频采集卡"))} :
                (await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture)).Where(x=>x.IsEnabled)
                    .Select(x=>(x.Id,x.Name)).ToArray();
            if(version==_phoneScan)_receivers=inputs;
        }
        catch(Exception) { if(version==_phoneScan)_receivers=[]; }
        if(version!=_phoneScan || _closing || !_phone || _sheet!=Sheet.Sources)return;
        _detectingPhone=false;
        Render(false);
    }

    private void PhoneCamera(string id)
    {
        if(Program.Inspect!=null || Phase!=RecorderPhase.Picking || !_phone ||
            !_receivers.Any(x=>x.Id==id))return;
        _flow.Cancel();
        ResetPhone();
        OpenEditor(null,2,id);
    }

    private async void LinkPhone(string uri)
    {
        if(Program.Inspect!=null || _awaitingCast)return;
        int version=++_phoneScan;
        var known=_choices.Select(c=>(c.Handle,c.ProcessId)).ToHashSet();
        _awaitingCast=true;
        Render(false);
        try
        {
            if(!await Launcher.LaunchUriAsync(new Uri(uri)))throw new InvalidOperationException();
            // Poll only after an explicit wireless action and only on this
            // sheet. A new window is a candidate, never a recording command.
            for(int n=0;n<25;n++)
            {
                await Task.Delay(1800);
                if(version!=_phoneScan || _closing || _mirror!=null || _sheet!=Sheet.Sources || !_phone)return;
                var windows=Native.ListWindows();
                if(windows.All(w=>known.Contains((w.Handle,w.ProcessId))))continue;
                LoadMirrors();
                if(_choices.Any(w=>!known.Contains((w.Handle,w.ProcessId)) &&
                   !string.IsNullOrEmpty(_mirrorKinds.GetValueOrDefault(w.ProcessId))))return;
                known=_choices.Select(c=>(c.Handle,c.ProcessId)).ToHashSet();
            }
        }
        catch(Exception){if(!_closing && version==_phoneScan)Toast(Ui("请在 Windows 设置中打开手机连接或无线显示器"));}
        finally
        {
            if(version==_phoneScan)
            {
                _awaitingCast=false;
                if(!_closing && _sheet==Sheet.Sources)Render(false);
            }
        }
    }

    private Canvas PhoneSources()
    {
        if (_mirror is { } source) return PhoneViewfinder(source);
        if (_usbPage)return AndroidSources();
        if (_applePage)return AppleSources();
        var mirrors=_choices.Where(w=>_showAllMirrors || _mirrorKinds.GetValueOrDefault(w.ProcessId,"")!="").ToList();
        int count=_phoneDevices?_receivers.Length:mirrors.Count;
        int height=Math.Clamp(count,1,3)*51;
        var card=Row(358,(_phoneDevices?203:268)+height);
        TitleRow(card,Ui("手机联动"),Dismiss);
        Place(card,Key(Label(Ui("刷新"),12.5,Accent,600),55,27,Ui("刷新手机来源"),
            ()=>ScanPhone(_phoneDevices),Wash,Well,9,false),246,14);
        PhoneTabs(card);
        var list=new StackPanel{Spacing=1};
        void Source(string name,string detail,string glyph,Action action)
        {
            var face=Row(316,50);
            Place(face,Box(33,33,10,Wash),5,8).Child=Center(Icon(glyph,Accent,18),33,33);
            Place(face,TextSlot(name,235,23,13,TextInk,610),50,3);
            Place(face,TextSlot(detail,235,18,11.5,Secondary),50,26);
            Place(face,Icon("arrow",Muted,12),296,19);
            list.Children.Add(Key(face,320,50,Ui("取景 · ")+name,action));
        }
        if (_phoneDevices)
        {
            foreach(var input in _receivers)Source(input.Name,Ui("选择设备后再开启预览"),"camera",()=>PhoneCamera(input.Id));
        }
        else foreach(var window in mirrors)
        {
            var kind=_mirrorKinds.GetValueOrDefault(window.ProcessId,"");
            Source(window.Name,(kind.Length>0?Ui(kind):Ui("窗口"))+"  ·  "+window.Subtitle,"phone",()=>
            {
                if(Phase!=RecorderPhase.Picking || !_phone)return;
                ++_phoneScan;_awaitingCast=false;
                if(_silentUsb?.Handle==window.Handle && _silentUsb.ProcessId==window.ProcessId)_phoneAudio=false;
                _mirror=window; Render(false);
            });
        }
        if(count==0)
            list.Children.Add(TextSlot(_detectingPhone?Ui("正在检测视频输入…"):_phoneDevices?Ui("未检测到采集设备"):_awaitingCast?Ui("等待投屏窗口出现…"):Ui("还没有识别到投屏窗口"),
                318,50,13,Secondary,500,HorizontalAlignment.Center));
        Place(card,new ScrollViewer { Width=338,Height=height,Content=list,
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled },14,102);
        int y=height+109;
        Divider(card,y);
        if(!_phoneDevices)
        {
            Place(card,Key(Label("手机连接",12,Accent,600),99,30,Ui("打开 Windows 手机连接"),
                ()=>LinkPhone("ms-settings:mobile-devices-addphone-direct"),Wash,Well,8),20,y+11);
            Place(card,Key(Label(Ui("无线显示"),12,TextInk,570),99,30,Ui("投影到此电脑"),
                ()=>LinkPhone("ms-settings:project"),Well),129,y+11);
            Place(card,Key(Label(_showAllMirrors?Ui("仅看投屏"):Ui("其他窗口"),12,TextInk,570),100,30,Ui("切换其他投屏窗口"),
                ()=>{_showAllMirrors=!_showAllMirrors;Render(false);},Well),238,y+11);
            y+=45;
        }
        void Note(string title,string message,int row)
        {
            Place(card,TextSlot(title,74,22,11.8,Secondary,600),20,row);
            Place(card,TextSlot(message,246,22,11.8,Secondary,470),92,row);
        }
        if(_phoneDevices)
        {
            Note(Ui("手机画面"),Ui("连接 HDMI 转 USB 采集卡并选择视频输入。"),y+9);
            Note(Ui("手机镜头"),Ui("也可选 Windows 已连接的手机摄像头。"),y+32);
            Note(Ui("设备声音"),Ui("请在准备页单独选择对应的音频输入。"),y+55);
        }
        else
        {
            Note(Ui("安卓"),Ui("插线选安卓 USB，无线投屏选上方入口。"),y+6);
            Note("iPhone",Ui("切到 iPhone / iPad 标签开启镜像。"),y+29);
            Note("iPad",Ui("也可接采集卡，在上方切到采集设备。"),y+52);
            Note(Ui("取景"),_awaitingCast?Ui("正在等待新窗口，最多等待 45 秒。"):Ui("选投屏窗口，确认画面后再开始录制。"),y+75);
        }
        return card;
    }

    private Canvas PhoneViewfinder(SourceChoice source)
    {
        var card=Row(358,394);
        TitleRow(card,Ui("手机取景"),Dismiss);
        Place(card,Key(Label(Ui("更换来源"),12,Accent,580),82,26,Ui("更换手机来源"),()=>ScanPhone(false),Wash),220,15);
        _viewfinder=Place(card,Box(318,214,10,Ink(0x111318)),20,54);
        _phoneStatus=Label(Ui("正在连接画面…"),12,Muted,520);
        _viewfinder.Child=Center(_phoneStatus,310,214);
        Place(card,TextSlot(source.Name,315,24,13,TextInk,600),21,275);
        bool silent=SilentMirror;
        string audio=silent?Ui("本次未转发声音，请返回 USB 页重新连接"):_microphone?Ui("投屏声音  ·  麦克风已开"):Ui("投屏声音  ·  仅所选应用");
        Place(card,TextSlot(audio,265,25,12,Secondary,480),21,298);
        Place(card,Toggle(Ui("录制投屏应用声音"),_phoneAudio,()=>
        {
            _phoneAudio=!_phoneAudio;
            Render(false);
        }),299,295).IsEnabled=!silent;
        string label=_settings.Countdown>0?UiF($"开始录制  ·  {_settings.Countdown} 秒倒计时"):Ui("开始录制");
        _phoneStart=Place(card,Key(Label(label,13,Inverse,620),318,39,Ui("开始录制手机画面"),
            ()=> { if (_mirror==source && _phone && Native.StillWindow(source))Choose(source); },
            Accent,Ink(0x2257B6),11,false),20,336);
        _phoneStart.IsEnabled=false;
        _viewfinder.Loaded+=(_,_)=>RefreshPhoneView(true);
        return card;
    }

    private void RefreshPhoneView(bool initial=false)
    {
        if(_viewfinder==null || !_viewfinder.IsLoaded || _phoneStart==null || _phoneStatus==null ||
            _mirror is not {} source || _sheet!=Sheet.Sources || !_phone || _closing)return;
        if (!initial && Environment.TickCount64<_nextPhoneUpdate)return;
        _nextPhoneUpdate=Environment.TickCount64+330;
        if (Program.Inspect!=null && !IsFixture(source))
        { _phoneStatus.Text=Ui("手机投屏预览");return; }
        if(!Native.StillWindow(source))
        {
            _thumbnail?.Dispose();_thumbnail=null;
            _phoneStatus.Text=Ui("请还原投屏窗口或重新选择");
            _phoneStart.IsEnabled=false;
            return;
        }
        var origin=_viewfinder.TransformToVisual(_root).TransformPoint(default);
        var bounds=new Native.Rect { Left=Px(origin.X+3),Top=Px(origin.Y+3),
            Right=Px(origin.X+_viewfinder.ActualWidth-3),Bottom=Px(origin.Y+_viewfinder.ActualHeight-3) };
        _phoneStart.IsEnabled=true;
        if (origin.Y<0 || bounds.Bottom>Px(_windowHeight))
        { _thumbnail?.Dispose();_thumbnail=null; return; }
        _thumbnail??=new MirrorThumbnail(_hwnd,source);
        string status=_thumbnail.Place(bounds)?"":Ui("窗口可录制，实时取景暂不可用");
        if(_phoneStatus.Text!=status)_phoneStatus.Text=status;
    }
}

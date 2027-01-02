using BaiCut.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Devices.Enumeration;

namespace BaiCut.Desktop;

internal sealed partial class RecorderWindow
{
    private enum InputSource { Microphone,Camera,System }
    private InputSource _input;
    private readonly InputPreview _preview=new();
    private bool _launchingStudio;
    private bool InputVisible=>_sheet==Sheet.Input && !_loadingDevices && _devices.Length>0 &&
        (_input==InputSource.Camera && _camera || _input==InputSource.Microphone && _microphone);
    private int _inputRevision;
    private bool _loadingDevices,_cameraHd,_deviceHd=true,_inputMirror;
    private bool StudioHd=>_studioMode==2?_deviceHd:_cameraHd;
    private string? _audioEndpoint,_videoEndpoint;
    private (string Id,string Label)[] _devices=[];
    // A window-only preference never expands to the system mix when the
    // user changes the capture source. The larger scope requires a new click.
    private bool SystemOn=>_phone?_phoneAudio:_settings.SystemAudio && (!_settings.OnlyAppAudio || !_settings.Screen);

    // A target selected by MCP can differ from the mode currently on the bar.
    // Neither a disabled input nor app-only consent may become desktop audio.
    private bool CaptureSound(bool display)=>SystemOn&&(!display||!_settings.OnlyAppAudio);

    private async void OpenInput(InputSource source)
    {
        if(Phase is not (RecorderPhase.Idle or RecorderPhase.Picking))return;
        LeaveRecorderGuide();
        if(Phase==RecorderPhase.Picking)_flow.Cancel();
        int revision=++_inputRevision;
        if(_sheet==Sheet.Input && source==_input){Dismiss();return;}
        _sheet=Sheet.Input;_toast=null;_input=source;
        _devices=[];
        _loadingDevices=source!=InputSource.System;
        Render();
        if(!_loadingDevices)return;
        try
        {
            // Enumeration alone never opens a disabled input. The visible
            // panel can preview only the input the user has turned on.
            var rows=Program.Inspect!=null?
                new[]{("fake-primary",source==InputSource.Camera?Ui("演示摄像头"):Ui("演示麦克风")),("fake-other",Ui("USB 设备"))}:
                (await DeviceInformation.FindAllAsync(source==InputSource.Camera?DeviceClass.VideoCapture:DeviceClass.AudioCapture))
                    .Where(x=>x.IsEnabled).Select(x=>(x.Id,x.Name)).ToArray();
            if(revision==_inputRevision)_devices=rows;
        }
        catch(Exception){if(revision==_inputRevision)_devices=[];}
        if(_closing || revision!=_inputRevision || _sheet!=Sheet.Input)return;
        _loadingDevices=false;
        Render(false);
    }

    private Canvas InputCard()
    {
        bool camera=_input==InputSource.Camera,sound=_input==InputSource.System;
        string label=sound?Ui("系统声音"):camera?Ui("摄像头"):_studioMode==2?Ui("设备声音"):Ui("麦克风");
        bool enabled=sound?SystemOn:camera?_camera:_microphone;
        int rows=sound?(_settings.Screen?1:2):1+Math.Max(_devices.Length,1);
        var selected=camera?_videoEndpoint:_audioEndpoint;
        bool missing=selected!=null && !_loadingDevices && !_devices.Any(x=>x.Id==selected);
        bool preview=InputVisible && !missing;
        if(!preview)_=_preview.Stop();
        var card=Row(290,60+rows*38+(camera?98:sound?46:36)+(preview?camera?352:52:0));
        TitleRow(card,label,Dismiss);
        void Set(bool value)
        {
            if(sound)
            {
                if(_settings.Screen)_settings.OnlyAppAudio=false;
                _settings.SystemAudio=value;
                _settings.Save();
            }
            else if(camera)_camera=value;
            else _microphone=value;
            Render(false);
        }
        Place(card,Toggle(label,enabled,()=>Set(!enabled)),195,13);
        Divider(card,51);
        int y=57;
        void Option(string name,bool check,Action choose)
        {
            var row=Row(268,36);
            Place(row,TextSlot(name,219,36,13,check?Accent:TextInk,check?610:500),10,0);
            if(check)Place(row,Icon("check",Accent,15),242,10);
            Place(card,Key(row,268,36,name,choose,check?Wash:null,Wash,8,false),11,y);y+=38;
        }
        if(sound)
        {
            Option(Ui("全部系统声音"),enabled && !_settings.OnlyAppAudio,()=>{_settings.OnlyAppAudio=false;Set(true);});
            if(!_settings.Screen)
                Option(Ui("仅录所选窗口的应用"),enabled && _settings.OnlyAppAudio,()=>{_settings.OnlyAppAudio=true;Set(true);});
            var tip=Label(_settings.Screen?Ui("录制默认播放设备上的声音。"):Ui("仅录所选应用时，包含它的子进程。其他应用和独立进程的声音不会自动加入。"),11.5,Secondary,450,250);
            tip.TextWrapping=TextWrapping.Wrap;
            tip.TextLineBounds=TextLineBounds.Full;
            tip.LineHeight=16;tip.MaxLines=2;
            Place(card,tip,20,y+2);
        }
        else
        {
            void Select(string? next)
            {
                if(camera)_videoEndpoint=next;else _audioEndpoint=next;
                Set(true);
            }
            Option(Ui("使用系统默认设备"),enabled && selected==null,()=>Select(null));
            foreach(var device in _devices)
                Option(device.Label,enabled && selected==device.Id,()=>Select(device.Id));
            if(_devices.Length==0)
            {
                Place(card,TextSlot(_loadingDevices?Ui("正在查找设备…"):Ui("未发现设备，请检查连接或系统权限"),254,34,12,Secondary),20,y);
                y+=38;
            }
            if(camera)
            {
                if(preview)
                {
                    Place(card,_preview.Show(true,selected,254,_inputMirror,container:card,background:_settings.CameraBackground,preferRate:_settings.PreferCameraRate),18,y+4);
                    y+=151;
                    Place(card,Icon("mirror",Secondary,16),20,y+11);
                    Place(card,TextSlot(Ui("镜像"),180,38,13),46,y);
                    PlaceSwitch(card,Toggle(Ui("摄像头镜像"),_inputMirror,()=>{_inputMirror=!_inputMirror;Render(false);}),y,38);
                    y+=39;
                    Place(card,TextSlot(Ui("录制时悬浮预览"),202,36,13),20,y);
                    PlaceSwitch(card,Toggle(Ui("录制时悬浮预览"),_settings.PreviewCamera,()=>SetCameraFloat(!_settings.PreviewCamera)),y,36);
                    Segment(card,y+39,Ui("外观"),CameraControlsLeft,[Ui("圆形"),Ui("圆角"),Ui("原比例")],_settings.CameraShape,n=>_settings.CameraShape=n);
                    Segment(card,y+79,Ui("AI 背景"),CameraControlsLeft,[Ui("原景"),Ui("抠图"),Ui("虚化")],(int)_settings.CameraBackground,
                        n=>_settings.CameraBackground=(PortraitBackground)n);
                    Segment(card,y+119,Ui("低光"),CameraControlsLeft,[Ui("帧率优先"),Ui("随设备")],_settings.PreferCameraRate?0:1,
                        n=>_settings.PreferCameraRate=n==0);
                    y+=162;
                }
                Divider(card,y+3);
                Segment(card,y+14,Ui("采集分辨率"),CameraControlsLeft,["720p","1080p"],_cameraHd?1:0,n=>_cameraHd=n==1);
                Place(card,Key(Label(Ui("单独录制摄像头…"),12.5,Accent,580),250,31,Ui("单独录制摄像头"),
                    ()=>OpenEditor(null,1),Wash,Well,9,false),20,y+56);
            }
            else
            {
                if(preview)
                {
                    Place(card,_preview.Show(false,selected,250,container:card),20,y+6);
                    y+=52;
                }
                string note=missing?Ui("已选设备断开，请重新选择。"):preview?Ui("只显示音量，关闭面板即停止预览。"):Ui("开启麦克风后，在这里检查输入电平。");
                Place(card,TextSlot(note,253,24,11.5,Secondary),20,y+1);
            }
        }
        return card;
    }
}

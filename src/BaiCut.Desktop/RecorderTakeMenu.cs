using System.Diagnostics;
using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace BaiCut.Desktop;

internal sealed partial class RecorderWindow
{
    private bool _qualityWarning;
    private Border[]? _levelBars;
    private Canvas? _keyboardGlyph;
    private DesktopParts HiddenParts=>
        (_settings.HideDesktopFiles?DesktopParts.Files:0) | (_settings.HideTaskbar?DesktopParts.Taskbar:0);

    private Canvas LevelBars()
    {
        var meter=Row(20,19);
        _levelBars=new Border[5];
        for(int i=0;i<_levelBars.Length;i++)
        {
            var bar=_levelBars[i]=Place(meter,Box(2.2,18,1.1,Secondary),1+4*i,.5);
            bar.UseLayoutRounding=false;
            bar.CenterPoint=new(1.1f,9,0);bar.Scale=new(1,1f/6,1);
        }
        return meter;
    }

    private void UpdateSignal(RecordingSession session)
    {
        bool paused=Phase==RecorderPhase.Paused;
        if(_keyboardGlyph!=null)_keyboardGlyph.Opacity=!paused && _pointerCapture?.RecentShortcut==true?1:.42;
        if(_levelBars!=null)
        {
            double strength=paused?0:Math.Clamp(Math.Sqrt(session.MicrophoneLevel)*1.65,0,1);
            for(int i=0;i<_levelBars.Length;i++)
            {
                var bar=_levelBars[i];
                int h=3+(int)Math.Round(strength*(i switch {0=>6,1=>11,2=>15,3=>9,_=>5}));
                InterfaceMotion.Meter(bar,h/18f);
            }
        }
        var current=_health.Observe((long)session.Elapsed.TotalMilliseconds,session.Written,session.Dropped,paused);
        if(current.Warn==_qualityWarning || _sheet==Sheet.ConfirmTake || _dragging)return;
        _qualityWarning=current.Warn;
        if(_qualityWarning)_compact=false;
        Render(false);
    }

    private void FlipDesktop(DesktopParts part)
    {
        if(_phone || _studioMode!=0 || !_settings.Screen || Phase is not (RecorderPhase.Idle or RecorderPhase.Live or RecorderPhase.Paused))return;
        if(part==DesktopParts.Files)_settings.HideDesktopFiles=!_settings.HideDesktopFiles;
        else if(part==DesktopParts.Taskbar)_settings.HideTaskbar=!_settings.HideTaskbar;
        if(_screenCapture)_session?.HideDesktop(HiddenParts);
        if(!_settings.Save()){_sheet=Sheet.None;Toast(Ui("本次已更改，无法保存设置"));return;}
        Render(false);
    }

    private void VisibilityRow(Canvas card,int y,string title,DesktopParts item)
    {
        var active=HiddenParts.HasFlag(item);
        Place(card,TextSlot(title,214,34,12.5),20,y);
        PlaceSwitch(card,Toggle(title,active,()=>FlipDesktop(item)),y,34);
    }

    private void ShowRecordingInfo()
    {
        _toast=null;
        _sheet=Sheet.RecordingInfo;
        Render();
    }

    private Canvas LiveMenu()
    {
        bool screen=_screenCapture;
        var panel=Row(290,(screen?300:212)+(_camera?38:0));
        Place(panel,TextSlot(Ui("录制操作"),180,23,12,Secondary,560),20,10);
        Place(panel,Key(Icon("close",Secondary,13),23,23,Ui("关闭"),Dismiss,Well,Wash,12),252,10);
        int y=39;
        void ActionRow(string caption,string icon,Action action,string? detail=null,bool danger=false,bool? selected=null)
        {
            var row=Row(270,36);
            Place(row,Icon(icon,danger?Danger:Secondary,16),10,10);
            Place(row,TextSlot(caption,detail==null?222:134,36,13,danger?Danger:TextInk,520),35,0);
            if(detail!=null)Place(row,TextSlot(detail,103,36,11.5,Muted,500,HorizontalAlignment.Right),156,0);
            if(selected==true)Place(row,Icon("check",Accent,15),243,10);
            var key=Key(row,270,36,caption,action,null,danger?Ink(0xDC4141,25):Wash,8,false);
            if(selected!=null)AutomationProperties.SetHelpText(key,selected==true?Ui("已开启"):Ui("已关闭"));
            Place(panel,key,10,y);y+=38;
        }
        void Rule(){Divider(panel,y+4);y+=12;}
        ActionRow(Ui("添加录制标记"),"flag",AddMarker,_markerKey);
        ActionRow(Ui("录制信息"),"info",ShowRecordingInfo,_camera?Ui("摄像头 · 已开"):$"{_settings.Fps} fps");
        if(_camera)ActionRow(_bubble==null?Ui("显示摄像头预览"):Ui("隐藏摄像头预览"),"camera",()=>SetCameraFloat(_bubble==null));
        Rule();
        if(screen)
        {
            ActionRow(Ui("录制画面中隐藏桌面文件"),"folder",()=>FlipDesktop(DesktopParts.Files),selected:_settings.HideDesktopFiles);
            ActionRow(Ui("录制画面中隐藏任务栏"),"monitor",()=>FlipDesktop(DesktopParts.Taskbar),selected:_settings.HideTaskbar);
            Rule();
        }
        ActionRow(Ui("重新录制…"),"redo",()=>AskToFinish(TakeEnd.Restart));
        ActionRow(Ui("丢弃这次录制…"),"bin",()=>AskToFinish(TakeEnd.Discard),danger:true);
        return panel;
    }

    private Canvas ConfirmTakeCard()
    {
        var action=_confirmation;
        var id=_confirmationId;
        bool restart=action==TakeEnd.Restart;
        var panel=Row(326,164);
        Place(panel,Box(34,34,11,restart?Wash:Ink(0xDE4848,23)),17,17);
        Place(panel,Icon(restart?"redo":"bin",restart?Accent:Danger,19),24.5,24.5);
        Place(panel,TextSlot(restart?Ui("停止当前录制并重新开始？"):Ui("将这次录制移到回收站？"),251,34,15,TextInk,660),60,17);
        var body=Label(restart?Ui("这条素材会移入 BaiCut 回收站。随后使用原来的录制对象和设置开始新的一条。"):
            Ui("这条素材会移入 BaiCut 回收站。可从「文件与画质」找回，其他录制不受影响。"),12.5,Secondary,470,286);
        body.TextWrapping=TextWrapping.Wrap;body.TextLineBounds=TextLineBounds.Full;body.LineHeight=19;body.MaxLines=3;
        Place(panel,body,20,60);
        string label=restart?Ui("重新录制"):Ui("移到回收站");
        Place(panel,Key(Label(Ui("取消"),13,TextInk,570),84,34,Ui("取消"),Dismiss,Well,Wash,10,false),108,116);
        Place(panel,Key(Label(label,13,Ink(0xFFFFFF),620),106,34,label,()=>FinishTake(action,id),
            Ink(0xCD3A34),Ink(0xB72D28),10,false),200,116);
        return panel;
    }

    private void OpenBin()
    {
        if(Program.Inspect!=null)return;
        try
        {
            var bin=Directory.CreateDirectory(TakeArchive.Folder(_settings.Folder));
            if(bin.Attributes.HasFlag(FileAttributes.ReparsePoint))throw new IOException();
            Dismiss();
            Process.Start(new ProcessStartInfo(bin.FullName){UseShellExecute=true});
        }
        catch(Exception){ShowError(Ui("无法打开 BaiCut 回收站，请检查保存目录。"));}
    }
}

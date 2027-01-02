using BaiCut.Core;

namespace BaiCut.Desktop;

internal sealed partial class RecorderWindow
{
    internal bool AgentAvailable=>!_closing;
    internal bool AgentBusy=>Phase is not (RecorderPhase.Idle or RecorderPhase.Review)||_session!=null;
    internal long TakeNumber=>_flow.Generation;
    internal string AgentCaptureSettings(SourceChoice source)
    {
        if(AgentBusy||_closing||_phone||_studioMode!=0||_quitting)
            throw new InvalidOperationException(Ui("请先让录制条回到空闲的屏幕或窗口模式。"));
        string sound=!CaptureSound(source.Display)?Ui("关"):_settings.OnlyAppAudio?
            " · "+Ui("仅录所选窗口的应用"):" · "+Ui("全部系统声音");
        return $"{(source.Display?Ui("整屏"):Ui("窗口"))} · {source.Name}\n{_settings.Codec} · {_settings.Fps} fps"+
            UiF($"\n系统声{sound}  麦克风{(_microphone?Ui("开"):Ui("关"))}  摄像头{(_camera?Ui("开"):Ui("关"))}")+
            UiF($"\n鼠标跟随{(_settings.EditablePointer?Ui("开"):Ui("关"))}  组合键{(_settings.KeyboardHints?Ui("开"):Ui("关"))}  打字节奏{(_settings.TypingHints?Ui("开"):Ui("关"))}")+
            Ui("\n文件只保存到本机。助手在本次连接中可以暂停、继续或停止并保存。");
    }
    internal long AgentStart(SourceChoice selected,string approved,string project)
    {
        if(Program.Inspect!=null||AgentCaptureSettings(selected)!=approved||
            !(selected.Display?Native.Displays():Native.ListWindows()).Any(x=>x.Handle==selected.Handle&&
                x.Device==selected.Device&&x.ProcessId==selected.ProcessId&&x.Name==selected.Name))
            throw new InvalidOperationException(Ui("录制对象或设置已经变化，请重新准备。"));
        var target=selected.Open();
        LeaveRecorderGuide();
        if(!_flow.Begin())throw new InvalidOperationException(Ui("录制条正忙。"));
        _archiveKey=project;_archiveTitle=null;
        _crop=null;_toast=null;
        try{ArmTarget(selected,target);return _flow.Generation;}
        catch{_flow.Reset();Render();throw;}
    }
    internal object AgentCommand(string action,string id,long generation)
    {
        if(generation!=_flow.Generation||_closing)throw new InvalidOperationException(Ui("该录制已结束。"));
        switch(action)
        {
            case "status":break;
            case "pause" when Phase==RecorderPhase.Live:Pause();break;
            case "resume" when Phase==RecorderPhase.Paused:Pause();break;
            case "stop" when Phase is RecorderPhase.Live or RecorderPhase.Paused:Stop();break;
            case "stop" when Phase==RecorderPhase.Countdown:Dismiss();_flow.Cancel();Render();break;
            default:throw new InvalidOperationException(Ui("当前录制状态下不可执行该操作。"));
        }
        return new{recordingId=id,phase=Phase.ToString().ToLowerInvariant(),seconds=_session?.Elapsed.TotalSeconds??0,
            saved=Phase==RecorderPhase.Review&&_last!=null};
    }
}

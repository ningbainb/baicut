#if BAICUT_DIAGNOSTICS
using System.Diagnostics;
using BaiCut.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;

namespace BaiCut.Desktop;

internal static class MotionCheck
{
    internal static void Measure(string name,int count,Action<int> act)
    {
        act(0);act(1);
        long before=GC.GetAllocatedBytesForCurrentThread();
        long start=Stopwatch.GetTimestamp();
        for(int i=0;i<count;i++)act(i);
        double elapsed=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        long bytes=GC.GetAllocatedBytesForCurrentThread()-before;
        Program.Trace($"{name} · {count} changes · {elapsed/count:F3} ms and {bytes/count} managed bytes/change on UI thread");
    }

    internal static async Task Feedback(Button key)
    {
        var rest=key.Background;
        var size=key.ActualSize;
        var template=(FrameworkElement)Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(key,0);
        var wash=(Border)template.FindName("Wash");
        var face=(ContentPresenter)template.FindName("Face");
        foreach(var (state,alpha) in new[]{("PointerOver",.58333),("Pressed",1.0),("Normal",0.0)})
        {
            if(!VisualStateManager.GoToState(key,state,true))throw new InvalidOperationException(state);
            await Task.Delay(155);
            if(wash==null || Math.Abs(wash.Opacity-alpha)>.002 ||
                Math.Abs(face.Opacity-(state=="Pressed"?.84:1))>.002 || !ReferenceEquals(rest,key.Background) ||
                key.ActualSize!=size || key.Scale!=System.Numerics.Vector3.One)
                throw new InvalidOperationException($"Incorrect {state} feedback; alpha {wash?.Opacity} size {key.ActualSize}");
        }
        Program.Trace($"Contact OK · motion {InterfaceMotion.Allowed}");
    }
}

internal sealed partial class EditorWindow
{
    private async Task CheckEditorMotion(string folder,Func<Func<bool>,string,Task> wait)
    {
        await ImportMany([Path.Combine(folder,"sample.mp4")]);
        await wait(()=>Ready&&!_opening&&_player!=null,"Clip");
        SwitchTab(Inspector.Library);
        await Task.Delay(330);
        await MotionCheck.Feedback(_nav[Inspector.Captions]);
        var libraryIcon=_nav[Inspector.Library].Content;
        _session!.SetDialogue(new CaptionTrack([new(Guid.NewGuid(),0,180000,"穿过山谷","Through the valley")]));
        _cueId=Edit.Dialogue.Cues[0].Id;
        DrawTimeline();
        MotionCheck.Measure("Rail",16,i=>{
            _shelf=i%2==0?Inspector.Captions:Inspector.Library;
            DrawRailButtons();
        });
        var strip=_stripFaces[0];
        SwitchTab(Inspector.Captions,fromRail:true);
        if(!ReferenceEquals(strip,_stripFaces[0]) || _cueFaces.Count!=1)
            throw new InvalidOperationException("Unexpected timeline rebuild during shelf navigation");
        await Task.Delay(400);
        Program.Trace($"Slide {_pageIndicator.Translation.Y:F1} / {2*(_pageHeight+_pageList.Spacing):F1}");
        if(Math.Abs(_pageIndicator.Translation.Y-2*(_pageHeight+_pageList.Spacing))>.6)
            throw new InvalidOperationException("The highlight did not reach captions");
        await Inspection.SaveAsync(_root,folder,"caption-shelf",1120);
        var side=_inspector.Children[0];
        var language=Inspection.Descendants(_inspector).OfType<Button>().First(b=>AutomationProperties.GetName(b)==Ui("显示第二语言"));
        bool wasBilingual=Edit.Dialogue.Style.ShowSecondary;
        var peer=new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(language);
        ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)peer).Invoke();
        await wait(()=>Edit.Dialogue.Style.ShowSecondary!=wasBilingual,"Subtitle switch");
        if(!ReferenceEquals(side,_inspector.Children[0]))throw new InvalidOperationException("Recreated subtitle controls");
        int quality=_quality;
        _quality=2160;PositionQuality(true);
        await Task.Delay(300);
        if(_qualityPill.Translation.X!=38)throw new InvalidOperationException("Resolution selector");
        _quality=quality;PositionQuality(true);
        SwitchTab(Inspector.Assistant,fromRail:true);
        if(ReferenceEquals(strip,_stripFaces[0]))throw new InvalidOperationException("A changed edit retained a stale timeline");
        strip=_stripFaces[0];
        await Task.Delay(50);
        SwitchTab(Inspector.Soundtrack,fromRail:true);
        await Task.Delay(55);
        SwitchTab(Inspector.Library,fromRail:true);
        if(!ReferenceEquals(strip,_stripFaces[0]))throw new InvalidOperationException("Media strip recreated");
        await Task.Delay(450);
        if(_activePage!=Inspector.Library || _shelf!=Inspector.Library || _bin.Visibility!=Visibility.Visible)
            throw new InvalidOperationException("Wrong final page");
        Program.Trace($"Slide back {_pageIndicator.Translation.Y:F1} / 0");
        if(_nav[Inspector.Library].Content!=libraryIcon || Math.Abs(_pageIndicator.Translation.Y)>.6)
            throw new InvalidOperationException("Rail rebuilt or failed to settle");
        var menu=InterfaceMotion.Menu();
        menu.Items.Add(new MenuFlyoutItem{Text="Synthetic"});
        menu.ShowAt(_nav[Inspector.Library]);
        await Task.Delay(260);
        bool shown=menu.IsOpen;
        menu.Hide();
        await Task.Delay(120);
        if(!shown || (InterfaceMotion.Allowed && InterfaceMotion.MenuEntrances==0))
            throw new InvalidOperationException("Menu not presented");
        ShowEditorHelp();await Task.Delay(240);HideGuide();
        var dialog=EditorPreferences();
        await wait(()=>_checkedSheet is {IsLoaded:true},"Settings dialog");
        await Task.Delay(240);_checkedSheet?.Hide();await dialog;
        Notify("A");
        _noticeTimer!.Stop();_noticeTimer.Interval=TimeSpan.FromMilliseconds(20);_noticeTimer.Start();
        await Task.Delay(65);Notify("B");await Task.Delay(230);
        if(_toastText.Text!="B" || _toastBox.Visibility!=Visibility.Visible || _toastBox.Opacity<.99)
            throw new InvalidOperationException("Overlapping notices");
        InterfaceMotion.ReduceForCheck();SwitchTab(Inspector.Soundtrack);
        if(_pageIndicator.Translation.Y!=3*(_pageHeight+_pageList.Spacing))throw new InvalidOperationException("Reduced motion indicator");
        Program.Trace("Editor motion OK");
    }
}

internal sealed partial class RecorderWindow
{
    private async Task CheckBarMotion(string folder)
    {
        await Task.Delay(220);
        var original=_bar;
        await MotionCheck.Feedback(Inspection.Descendants(_bar!).OfType<Button>().First(b=>AutomationProperties.GetName(b)==Ui("录制设置")));
        MotionCheck.Measure("Settings open/close",6,i=>{_sheet=i%2==0?Sheet.Settings:Sheet.None;Render(false);});
        Settings();
        await Task.Delay(260);
        if(_bar!=original || _card==null || _card.Opacity<.99 || _card.Translation!=System.Numerics.Vector3.Zero)
            throw new InvalidOperationException("Settings did not settle on the mounted bar");
        await Inspection.SaveAsync(_root,folder,"settings");
        Dismiss();
        if(_motion && (_card==null||_card.IsHitTestVisible))throw new InvalidOperationException("Closing panel was interactive");
        await Task.Delay(30);
        Settings();
        await Task.Delay(300);
        if(_sheet!=Sheet.Settings||_card==null||!_card.IsHitTestVisible)throw new InvalidOperationException("Late dismissal");
        Dismiss();
        await Task.Delay(210);
        _flow.Begin();_flow.Arm();_flow.Start();_flow.Live();
        Render(false);
        await Task.Delay(300);
        ToggleCompact();await Task.Delay(70);ToggleCompact();
        await Task.Delay(420);
        if(_compact||_animating||_bar==null||_bar.Width!=_barWidth||_card!=null)throw new InvalidOperationException("Interrupted island sizing");
        var mounted=_bar;
        _sheet=Sheet.Details;Render();await Task.Delay(245);
        if(mounted!=_bar)throw new InvalidOperationException("Live controls replaced");
        InterfaceMotion.ReduceForCheck();Dismiss();
        if(_card!=null || _retiringCard!=null)throw new InvalidOperationException("Reduced-motion dismissal");
        _flow.Stop();_flow.Complete();_flow.Reset();
        Program.Trace("Recorder motion OK");
    }
}
#endif

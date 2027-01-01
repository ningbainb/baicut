using System.Diagnostics;
using BaiCut.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace BaiCut.Desktop;

// A single proportional scroll clock for the floating script and camera overlay.
// Never run a timer, change text or read a device while the script is idle.
internal sealed class PrompterScroll(ScrollViewer view,PrompterStore store)
{
    private long _last;
    private double _offset;
    public bool Running {get;private set;}
    public event Action? Changed;
    public void Attach()
    {
        view.AddHandler(UIElement.PointerWheelChangedEvent,new PointerEventHandler((_,_)=>Pause()),true);
        view.AddHandler(UIElement.PointerPressedEvent,new PointerEventHandler((_,_)=>Pause()),true);
        view.Unloaded+=(_,_)=>Pause();
    }
    public void Play(bool restart=false)
    {
        if(Running || view.ScrollableHeight<=0)return;
        _offset=restart?0:PrompterDraft.ResumeAt(view.VerticalOffset,view.ScrollableHeight);
        _last=Stopwatch.GetTimestamp();
        Running=true;
        CompositionTarget.Rendering+=RenderFrame;
        Changed?.Invoke();
    }
    public void Pause()
    {
        if(!Running)return;
        Running=false;
        CompositionTarget.Rendering-=RenderFrame;
        Changed?.Invoke();
    }
    public void StartOver()
    {
        Pause();
        view.ChangeView(null,0,null,true);
    }
    private void RenderFrame(object? sender,object args)
    {
        if(!Running)return;
        long now=Stopwatch.GetTimestamp();
        var end=view.ScrollableHeight;
        _offset=store.Draft.Advance(_offset,end,Stopwatch.GetElapsedTime(_last,now).TotalSeconds);
        _last=now;
        view.ChangeView(null,_offset,null,true);
        if(_offset>=end)Pause();
    }
}

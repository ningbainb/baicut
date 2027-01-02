using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    // Only the card currently under the pointer can animate. A single timer
    // handles dwell and playback, and has no reference to a tile when idle.
    private DispatcherQueueTimer? _hoverClock;
    private Button? _hoverOwner;
    private Action? _hoverTileTick, _restorePoster;
    private int _hoverEpoch;

    private bool PreviewCurrent(int epoch) => epoch==_hoverEpoch && _hoverOwner is {IsLoaded:true}
        && !_closed && !Playing && InterfaceMotion.Allowed;

    private void BeginHover(Button key, Action restore, Action show, int ms, bool repeat)
    {
        if(!InterfaceMotion.Allowed || _closed || Playing || _hoverOwner==key)return;
        StopHover();
        _hoverOwner=key;
        _restorePoster=restore;
        PlayHover(show,ms,repeat);
    }

    private void PlayHover(Action frame,int ms,bool repeat)
    {
        if(_hoverClock==null)
        {
            _hoverClock=DispatcherQueue.CreateTimer();
            _hoverClock.Tick+=(_,_)=>{
                if(PreviewCurrent(_hoverEpoch))_hoverTileTick?.Invoke();
                else StopHover();
            };
        }
        _hoverClock.Stop();
        _hoverTileTick=frame;
        _hoverClock.Interval=TimeSpan.FromMilliseconds(ms);
        _hoverClock.IsRepeating=repeat;
        _hoverClock.Start();
    }

    private void StopHover(Button? key=null)
    {
        if(_hoverOwner==null || (key!=null && key!=_hoverOwner))return;
        ++_hoverEpoch;
        _hoverClock?.Stop();
        _hoverOwner=null;
        _hoverTileTick=null;
        var restore=_restorePoster;
        _restorePoster=null;
        restore?.Invoke();
    }
}

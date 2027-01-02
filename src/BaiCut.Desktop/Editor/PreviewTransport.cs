using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Media.Core;
using Windows.Media.Playback;
using WinRT;

namespace BaiCut.Desktop;

// One editor clock. The normal player owns audio, composition and general
// formats. A simple silent original can present its swap chain directly.
internal sealed class PreviewTransport : IDisposable
{
    internal MediaPlayer? Media {get;}
    internal GpuPlayback? Direct {get;}
    internal event Action? Opened,Ended,SeekCompleted;
    internal event Action<string>? Failed;
    private SwapChainPanel? _panel;
    private SeekPresenter.IPanel? _host;
    private Grid? _parent;

    private readonly PreviewSound? _sound;
    internal PreviewTransport(GpuPlayback? direct,PreviewSound? sound=null)
    {
        _sound=sound;
        Direct=direct;
        if(direct!=null)
        {
            direct.SeekCompleted+=()=>SeekCompleted?.Invoke();
            if(sound==null)direct.Ended+=()=>Ended?.Invoke();
            direct.Failed+=message=>Failed?.Invoke(message);
        }
        if(direct==null||sound!=null)
        {
            Media=new(){AutoPlay=false,IsMuted=true,RealTimePlayback=true};
            Media.CommandManager.IsEnabled=false;
            if(direct==null)Media.PlaybackSession.SeekCompleted+=(_,_)=>SeekCompleted?.Invoke();
            Media.MediaOpened+=(_,_)=>Opened?.Invoke();
            Media.MediaEnded+=(_,_)=>Ended?.Invoke();
            Media.MediaFailed+=(_,e)=>Failed?.Invoke(e.ErrorMessage);
        }
    }

    internal void Open(Grid parent,MediaSource? source)
    {
        if(Direct==null){Media!.Source=source;return;}
        _parent=parent;
        _panel=new(){IsHitTestVisible=false};
        _panel.SizeChanged+=Resize;
        parent.Children.Insert(1,_panel);
        _host=_panel.As<SeekPresenter.IPanel>();
        _host.SetSwapChain(Direct.Chain);
        Direct.Resize(parent.Width,parent.Height);
        if(_sound==null)Opened?.Invoke();else Media!.Source=_sound.Source;
    }

    private void Resize(object sender,SizeChangedEventArgs e)
    {
        try{Direct!.Resize(e.NewSize.Width,e.NewSize.Height);}
        catch(Exception ex){Failed?.Invoke(ex.Message);}
    }

    internal void Play(){Media?.Play();Direct?.Play();}
    internal void Pause(){Direct?.Pause();Media?.Pause();}
    internal bool IsLoopingEnabled
    {
        set{if(Direct!=null)Direct.Loop=value;if(Media!=null)Media.IsLoopingEnabled=value;}
    }
    internal bool Playing=>Media!=null?Media.PlaybackSession.PlaybackState==MediaPlaybackState.Playing:Direct!.Playing;
    internal TimeSpan NaturalDuration=>Direct?.Duration??Media!.PlaybackSession.NaturalDuration;
    internal TimeSpan Position
    {
        get
        {
            if(Media==null)return Direct!.Position;
            var at=Media.PlaybackSession.Position;
            if(Direct!=null&&Playing)Direct.Synchronize(at);
            return at;
        }
        set{if(Direct!=null)Direct.Position=value;if(Media!=null)Media.PlaybackSession.Position=value;}
    }
    internal double PlaybackRate
    {
        set{if(Direct!=null)Direct.Rate=value;if(Media!=null)Media.PlaybackSession.PlaybackRate=value;}
    }

    public void Dispose()
    {
        if(_panel!=null)
        {
            _panel.SizeChanged-=Resize;
            try{_host?.SetSwapChain(0);}catch(System.Runtime.InteropServices.COMException){}
            _parent!.Children.Remove(_panel);
        }
        Direct?.Dispose();
        if(Media!=null){Media.Source=null;Media.Dispose();}
        _sound?.Dispose();
    }
}

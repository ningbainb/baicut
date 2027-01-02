using System.Runtime.InteropServices;
using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinRT;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private readonly Canvas _angleCanvas=new(){IsHitTestVisible=false};
    private AnglePlayback? _angles;
    private bool _angleUnavailable;
    private PortraitClock? _portraitClock;
    private double PortraitZoom=>_portraitClock?.ZoomAt(_position)??1;

    // Audio always plays through the master player. Timed video with its
    // own audible mix and stacks containing photos stay in MediaComposition.
    private sealed class AnglePlayback : IDisposable
    {
        private readonly List<(SwapChainPanel View,SeekPresenter.IPanel Host)> _views=[];
        private readonly Canvas _canvas;
        private readonly PortraitClock? _clock;
        private readonly CaptureSize _size;
        private readonly AngleSurface.Feed[] _feeds;
        private AngleSurface? _output;
        private bool _disposed;
        private double _width=-1,_height=-1;

        internal static AngleSurface.Feed[]? Plan(EditSnapshot edit,IReadOnlyDictionary<Guid,StudioTrack> tracks,CaptureSize size)
        {
            if(!AngleSurface.Supported)return null;
            var layers=LayerLanes.PlaybackRuns(edit.Layers).Where(l=>!l.AudioOnly).ToArray();
            if(layers.Length is <1 or >6 || layers.Length==1 && layers[0].Portrait==null)return null;
            var feeds=new List<AngleSurface.Feed>();
            long pixels=0;
            foreach(var l in layers)
            {
                if(l.Kind!=LayerType.Video || l.Portrait==null && l.Framing is {Zoom:>100} || l.Opacity==0 ||
                   !tracks.TryGetValue(l.MediaId,out var media) || !media.CanPlayPlane ||
                   l.Offset>=media.Duration || l.Start>=edit.Duration ||
                   media.HasAudio && l.Volume>0)return null;
                var asset=media.AngleSource(l.MediaId);
                if(!PausedVideo.Supports(asset))return null;
                pixels+=media.SourcePixels;
                var extent=media.Frame(l,size);
                if(l.Portrait is {} style)
                {
                    var b=style.Layout(l,size.Width,size.Height,media.Width,media.Height,style.DuringZoom>100?2:1).Bounds;
                    if(style.Moves?.Length>0)b=new(0,0,size.Width,size.Height);
                    int x=Math.Max(0,b.X),y=Math.Max(0,b.Y);
                    extent=new(x,y,Math.Min(b.X+b.Width,size.Width)-x,Math.Min(b.Y+b.Height,size.Height)-y);
                }
                feeds.Add(new(asset,l,extent,size));
            }
            if(pixels>2L*1920*1080)return null;
            if(layers.Any(l=>l.Portrait!=null) && (feeds.Count>1?
                AngleClock.Join(feeds.Select(f=>f.Box).ToArray())==null:
                (long)feeds[0].Box.Width*feeds[0].Box.Height>1920*1080))return null;
            return feeds.ToArray();
        }

        internal AnglePlayback(Canvas surface,AngleSurface.Feed[] feeds,CaptureSize size,PortraitClock? clock)
        {
            _canvas=surface;_feeds=feeds;_size=size;_clock=clock;
        }

        internal async Task Connect(Action fallback)
        {
            var queue=_canvas.DispatcherQueue;
            var output=await Task.Run(()=>new AngleSurface(_feeds,()=>
                queue.TryEnqueue(()=>{if(!_disposed)fallback();}),_clock));
            if(_disposed){output.Dispose();return;}
            _output=output;
            bool grouped=output.GroupBox!=null;
            int count=grouped?1:_feeds.Length;
            for(int i=0;i<count;i++)
            {
                var view=new SwapChainPanel{IsHitTestVisible=false,Opacity=grouped?1:_feeds[i].Layer.Opacity/100d};
                _canvas.Children.Add(view);
                var host=view.As<SeekPresenter.IPanel>();
                _views.Add((view,host));
                host.SetSwapChain(output.Chain(i));
            }
        }

        internal bool Parked=>_output?.Parked==true;
#if BAICUT_DIAGNOSTICS
        internal bool[] Workers()=>_output?.DiagnosticWorkers()??[];
#endif
        internal int[] Presented()=>_output?.Presented()??[];
        internal object[]? Cadence()=>_output?.Cadence();
        internal void Sync(long tick,bool playing,double speed,bool force=false)=>_output?.Sync(tick,playing,speed,force);

        internal void Layout(double width,double height)
        {
            if(_output==null || width<=0 || height<=0 || width==_width && height==_height)return;
            _width=width;_height=height;
            for(int i=0;i<_views.Count;i++)
            {
                var r=_output.GroupBox??_feeds[i].Box;
                var view=_views[i].View;
                Canvas.SetLeft(view,width*r.X/_size.Width);Canvas.SetTop(view,height*r.Y/_size.Height);
                view.Width=width*r.Width/_size.Width;view.Height=height*r.Height/_size.Height;
                _output.Resize(i,view.Width,view.Height);
            }
        }

        internal void At(long tick)
        {
            if(_output?.GroupBox!=null)return; // Visibility is latched with the video frame.
            for(int i=0;i<_views.Count;i++)
            {
                var layer=_feeds[i].Layer;
                var view=_views[i].View;
                var end=layer.Start+Math.Min(layer.Length,_feeds[i].Source.Duration-layer.Offset);
                var next=tick>=layer.Start && tick<end?Visibility.Visible:Visibility.Collapsed;
                if(view.Visibility!=next)view.Visibility=next;
            }
        }

        public void Dispose()
        {
            if(_disposed)return;
            _disposed=true;
            foreach(var view in _views)
                try{view.Host.SetSwapChain(0);}catch(COMException){}
            _views.Clear();_canvas.Children.Clear();
            _output?.Dispose();_output=null;
        }
    }
}

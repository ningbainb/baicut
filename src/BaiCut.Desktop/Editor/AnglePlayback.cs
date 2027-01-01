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

    // Audio always plays through the master player. Timed video with its
    // own audible mix and stacks containing photos stay in MediaComposition.
    private sealed class AnglePlayback : IDisposable
    {
        private readonly List<(SwapChainPanel View,SeekPresenter.IPanel Host)> _views=[];
        private readonly Canvas _canvas;
        private readonly CaptureSize _size;
        private readonly AngleSurface.Feed[] _feeds;
        private AngleSurface? _output;
        private bool _disposed;
        private double _width=-1,_height=-1;

        internal static AngleSurface.Feed[]? Plan(EditSnapshot edit,IReadOnlyDictionary<Guid,StudioTrack> tracks,CaptureSize size)
        {
            if(!AngleSurface.Supported)return null;
            var layers=LayerLanes.PlaybackRuns(edit.Layers).Where(l=>!l.AudioOnly).ToArray();
            if(layers.Length is <2 or >6)return null;
            var feeds=new List<AngleSurface.Feed>();
            long pixels=0;
            foreach(var l in layers)
            {
                if(l.Kind!=LayerType.Video || l.Framing is {Zoom:>100} || l.Opacity==0 ||
                   !tracks.TryGetValue(l.MediaId,out var media) || !media.CanPlayPlane ||
                   l.Offset>=media.Duration || l.Start>=edit.Duration ||
                   media.HasAudio && l.Volume>0)return null;
                var asset=media.AngleSource(l.MediaId);
                if(!PausedVideo.Supports(asset))return null;
                pixels+=media.SourcePixels;
                feeds.Add(new(asset,l,media.Frame(l,size)));
            }
            return pixels<=2L*1920*1080?feeds.ToArray():null;
        }

        internal AnglePlayback(Canvas surface,AngleSurface.Feed[] feeds,CaptureSize size)
        {
            _canvas=surface;_feeds=feeds;_size=size;
        }

        internal async Task Connect(Action fallback)
        {
            var queue=_canvas.DispatcherQueue;
            var output=await Task.Run(()=>new AngleSurface(_feeds,()=>
                queue.TryEnqueue(()=>{if(!_disposed)fallback();})));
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

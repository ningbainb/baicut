using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    // System move loops started inside XAML PointerPressed could outlive mouse-up.
    // Use real non-client hit regions instead. Windows owns drag, snap, double-click
    // and cancellation, even when a busy editor hasn't consumed pointer messages.
    private sealed record CaptionBand(FrameworkElement Area,FrameworkElement[] Exclude);
    private readonly List<CaptionBand> _captions=[];
    private bool _captionQueued;
    private XamlRoot? _captionRoot;

    private void BindCaption(FrameworkElement area,params FrameworkElement[] exclude)
    {
        var band=new CaptionBand(area,exclude);
        area.Loaded+=(_,_)=>{
            if(_closed)return;
            if(!_captions.Contains(band))_captions.Add(band);
            if(_captionRoot==null&&_root.XamlRoot is {} xaml)
            {
                _captionRoot=xaml;
                xaml.Changed+=CaptionRootChanged;
            }
            QueueCaption();
        };
        area.Unloaded+=(_,_)=>{_captions.Remove(band);QueueCaption();};
        area.SizeChanged+=(_,_)=>QueueCaption();
        foreach(var button in exclude)button.SizeChanged+=(_,_)=>QueueCaption();
    }

    private void CaptionRootChanged(XamlRoot sender,XamlRootChangedEventArgs args)=>QueueCaption();

    private void QueueCaption()
    {
        if(_captionQueued||_closed)return;
        _captionQueued=DispatcherQueue.TryEnqueue(()=>{
            _captionQueued=false;
            if(_closed||_root.XamlRoot is not {} xaml)return;
            var input=InputNonClientPointerSource.GetForWindowId(AppWindow.Id);
            var band=_captions.LastOrDefault(b=>b.Area.IsLoaded&&b.Area.Visibility==Visibility.Visible);
            if(band==null){input.ClearRegionRects(NonClientRegionKind.Caption);return;}
            double scale=xaml.RasterizationScale;
            var area=band.Area;
            var pos=area.TransformToVisual(_root).TransformPoint(default);
            int left=(int)Math.Ceiling(pos.X*scale),right=(int)Math.Floor((pos.X+area.ActualWidth)*scale);
            int top=(int)Math.Ceiling(pos.Y*scale),bottom=(int)Math.Floor((pos.Y+area.ActualHeight)*scale);
            var regions=new List<RectInt32>(2);
            void Gap(int end)
            {
                end=Math.Min(right,end);
                if(end>left&&bottom>top)regions.Add(new(left,top,end-left,bottom-top));
            }
            // Controls are supplied in visual order. Round inward to keep edge pixels clickable.
            foreach(var command in band.Exclude)
            {
                if(command.Visibility==Visibility.Collapsed||!command.IsLoaded)continue;
                double x=command.TransformToVisual(_root).TransformPoint(default).X;
                Gap((int)Math.Floor(x*scale));
                left=Math.Max(left,(int)Math.Ceiling((x+command.ActualWidth)*scale));
            }
            Gap(right);
            if(regions.Count==0)input.ClearRegionRects(NonClientRegionKind.Caption);
            else input.SetRegionRects(NonClientRegionKind.Caption,regions.ToArray());
        });
    }

    private void ReleaseCaption()
    {
        if(_captionRoot!=null)_captionRoot.Changed-=CaptionRootChanged;
        _captionRoot=null;
        _captions.Clear();
    }
}

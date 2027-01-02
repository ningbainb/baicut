using BaiCut.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    // DogSC TimelineScaleProjection: while navigating, move a lightweight
    // representation over the unchanged document. The interactive controls
    // are mounted once at rest. No new decoder or screenshot on this path.
    private readonly TimelineRaster _denseRaster=new();
    private sealed class Projection
    {
        internal readonly Canvas Host=new(){IsHitTestVisible=false,Background=ColorOf(0xFBFBFC)};
        internal readonly TimelineRaster Raster=new();
        internal readonly Image Ink=new(){IsHitTestVisible=false,Stretch=Stretch.Fill};
        private readonly List<TextBlock> _labels=[];
        private readonly List<(Border Clip,Image Tile)> _images=[];
        private int _textCount,_imageCount;
        private int _top;
        internal int Left;

        internal Projection()
        {
            Canvas.SetZIndex(Host,2);
            Host.Children.Add(Ink);
        }

        internal void Begin(int left,int top,int width,int height)
        {
            _top=top;Left=left;
            _textCount=_imageCount=0;
            Canvas.SetLeft(Host,left);
            Canvas.SetTop(Host,top);
            Host.Width=Ink.Width=width;
            Host.Height=Ink.Height=height;
            Raster.Begin(width,height);
            if(Ink.Source!=Raster.Bitmap)Ink.Source=Raster.Bitmap;
        }

        internal void Rect(double x,double right,double y,int height,uint paint,bool rounded=false)
        {
            if(right<x)return;
            int a=(int)Math.Floor(x)-Left;
            int b=Math.Max(a+1,(int)Math.Ceiling(right)-Left),row=(int)Math.Round(y)-_top;
            if(!rounded || b-a<12 || height<10){Raster.Fill(a,b,row,height,paint);return;}
            Raster.Fill(a+3,b-3,row,1,paint);
            Raster.Fill(a+1,b-1,row+1,2,paint);
            Raster.Fill(a,b,row+3,height-6,paint);
            Raster.Fill(a+1,b-1,row+height-3,2,paint);
            Raster.Fill(a+3,b-3,row+height-1,1,paint);
        }

        internal void Label(string value,double x,double y,double width,uint tone)
        {
            if(_textCount>=128 || width<8 || y+16<_top || y>_top+Raster.Height)return;
            if(_textCount==_labels.Count)
            {
                var label=ClockText("",10.5,Sub);
                Canvas.SetZIndex(label,2);
                _labels.Add(Pin(Host,label,0,0));
            }
            var item=_labels[_textCount++];
            if(item.Text!=value)item.Text=value;
            item.Foreground=ColorOf(tone);
            item.Width=Math.Min(width,Math.Max(0,Left+Raster.Width-x));
            Canvas.SetLeft(item,x-Left);Canvas.SetTop(item,y-_top);
            item.Visibility=Visibility.Visible;
        }

        internal void Frame(ImageSource image,double x,double width,bool first,bool last)
        {
            if(_imageCount>=80 || width<5 || _top>=127)return;
            if(_imageCount==_images.Count)
            {
                var frame=new Image{Stretch=Stretch.UniformToFill,IsHitTestVisible=false};
                var holder=Pin(Host,new Border{Height=60,Child=frame,IsHitTestVisible=false},0,0);
                _images.Add((holder,frame));
            }
            var (clip,tile)=_images[_imageCount++];
            if(tile.Source!=image)tile.Source=image;
            clip.Width=width;
            clip.CornerRadius=new CornerRadius(first?5:0,last?5:0,last?5:0,first?5:0);
            Canvas.SetLeft(clip,x-Left);Canvas.SetTop(clip,65-_top);
            clip.Visibility=Visibility.Visible;
        }

        internal void Commit()
        {
            for(int n=_textCount;n<_labels.Count;n++)_labels[n].Visibility=Visibility.Collapsed;
            for(int n=_imageCount;n<_images.Count;n++)
            {
                _images[n].Clip.Visibility=Visibility.Collapsed;
                _images[n].Tile.Source=null;
            }
            Raster.Commit();
        }

        internal void Release()
        {
            foreach(var image in _images)image.Tile.Source=null;
            foreach(var label in _labels)label.Text="";
            // A densely captioned viewport can transiently require more
            // controls. Retain only a small common set once the gesture ends.
            for(int i=_images.Count-1;i>=24;i--){Host.Children.Remove(_images[i].Clip);_images.RemoveAt(i);}
            for(int i=_labels.Count-1;i>=48;i--){Host.Children.Remove(_labels[i]);_labels.RemoveAt(i);}
            Ink.Source=null;
            Raster.Dispose();
        }
    }

    private Projection? _projection;
    private bool _projecting,_projectionDirty;
    private double _paintedOffset,_paintedTop;
    private bool ProjectionNeedsUpdate(double offset)=>Math.Abs(offset-_paintedOffset)>65 ||
        Math.Abs(_scroll.VerticalOffset-_paintedTop)>26;

    private void EndProjection()
    {
        if(!_projecting)return;
        _finishView?.Stop();
        _projecting=_projectionDirty=false;
        _timeline.Children.Remove(_projection!.Host);
        _projection.Release();
    }

    private static readonly double[] TickSeconds=[.1,.2,.5,1,2,5,10,15,30,60,120,300,600,900,1800,3600,7200,14400];
    private double RulerStep()
    {
        double desired=Edit.Duration/90000d*92/_trackWidth;
        if(desired<.1 && _assets.TryGetValue(Edit.Clips[Edit.Find(_position)].SourceId,out var asset))
        {
            double fps=Math.Clamp(asset.Fps,1,240);
            return Math.Max(1,Math.Ceiling(desired*fps))/fps;
        }
        foreach(double step in TickSeconds)if(step>=desired)return step;
        return Math.Ceiling(desired);
    }

    private void PaintProjection(double offset)
    {
        if(!Ready || _closed || _scroll.ActualWidth<1 || _trackWidth<=0)return;
        var view=_projection??=new Projection();
        if(!_projecting)
        {
            _projecting=true;
            _timeline.Children.Add(view.Host);
        }
        _projectionDirty=false;
        _paintedOffset=offset;
        _paintedTop=_scroll.VerticalOffset;
        int left=Math.Max(0,(int)offset-100),top=Math.Max(0,(int)_scroll.VerticalOffset-40);
        int width=Math.Clamp((int)Math.Ceiling(_scroll.ActualWidth)+202,256,8192);
        int height=Math.Clamp((int)Math.Ceiling(_scroll.ActualHeight)+82,180,2048);
        view.Begin(left,top,width,height);
        double right=left+width;
        long begin=T(left),end=T(right);
        var state=Edit;
        uint faint=_dark?0xFF383B41:0xFFD6D9DE;
        uint tint=_dark?0xFF283B52:0xFFDBE6F8;
        uint blue=0xFF155FC5;
        if(top<30)
        {
            double step=RulerStep(),spacing=step*_trackWidth*90000/state.Duration;
            int first=Math.Max(0,(int)Math.Floor((left-Lead-80)/spacing));
            for(int i=first;Lead+i*spacing<Math.Min(right,Lead+_trackWidth);i++)
            {
                double x=Lead+i*spacing;
                view.Label(Stamp((long)Math.Round(i*step*90000),step<1),x+4,2,Math.Min(spacing-5,Lead+_trackWidth-x-4),Sub);
                for(int q=0;q<4;q++)
                {
                    double pos=x+q*spacing/4;
                    if(pos>Lead+_trackWidth)break;
                    view.Rect(pos,pos+1,q==0?23:26,q==0?6:3,faint);
                }
            }
            if(WorkRange is {} span)view.Rect(X(span.Start),X(span.End),26,2,blue);
            foreach(var mark in VisibleMarks(begin,end+1))
                view.Rect(X(mark.Stamp),Math.Max(X(mark.Stamp)+4,X(mark.End)),20,5,0xFFDE8428);
            view.Rect(Lead,Lead+_trackWidth,29,1,faint);
        }

        if(top<158)
        {
            int last=state.Find(end);
            var (from,to)=SelectedRange();
            for(int i=state.Find(begin);i<=last;i++)
            {
                var clip=state.Clips[i];
                double a=X(state.At(i)),b=X(state.At(i)+clip.Length);
                double x=Math.Max(a,left),r=Math.Min(Math.Max(a,b-(b-a<3?0:2)),right);
                bool chosen=GroupActive?_group.Primary.Contains(clip.Id):i>=from&&i<=to;
                view.Rect(x,r,63,64,chosen?blue:i%2==0?0xFF344E76:0xFF43628B,true);
                if(r-x>18 && !clip.HasMask && _thumbs.TryGetValue(clip.SourceId,out var frames) && frames.Length>0)
                {
                    for(double tx=x+2;tx<r-2;tx+=106)
                    {
                        double w=Math.Min(106,r-tx-2);
                        double local=clip.Start+clip.Length*(tx+w*.5-a)/(b-a);
                        int index=Math.Clamp((int)(frames.Length*local/_assets[clip.SourceId].Duration),0,frames.Length-1);
                        view.Frame(frames[index],tx,w,tx<=x+2,tx+w>=r-2.01);
                    }
                }
                if(_hideMotion)continue;
                if(_soundView)
                {
                    view.Rect(x,r,132,24,tint);
                    if(_peaks.TryGetValue(clip.SourceId,out var peaks) && peaks.Length>0)
                        for(double pos=x;pos<r;pos+=3)
                        {
                            double t=clip.Start+(pos-a)*clip.Length/(b-a);
                            int index=Math.Clamp((int)(t*peaks.Length/_assets[clip.SourceId].Duration),0,peaks.Length-1);
                            int h=(int)Math.Clamp(Math.Sqrt(peaks[index])*clip.Volume*11,1,11);
                            view.Rect(pos,pos+1,144-h,2*h,0xFF31957B);
                        }
                }
                else
                {
                    long origin=state.At(i)-clip.Start;
                    if(clip.Spatial!=null)foreach(var shot in clip.Spatial)
                        view.Rect(Math.Max(x,X(origin+shot.Start)),Math.Min(r,X(origin+shot.End)),132,23,tint);
                    if(clip.Pointer?.Moves!=null)foreach(var move in clip.Pointer.Moves)
                        view.Rect(Math.Max(x,X(origin+move.Start)),Math.Min(r,X(origin+move.End)),132,23,tint);
                }
            }
        }
        if(top<60 && !ShowMotionLane)
        {
            var cues=state.Dialogue.Cues;
            var selected=_tab==Inspector.Captions?CurrentCue?.Id:null;
            for(int i=state.Dialogue.Next(begin);i<cues.Count && cues[i].Start<=end;i++)
            {
                var cue=cues[i];
                double x=X(cue.Start),r=Math.Max(x,X(cue.End)-4);
                bool on=cue.Id==selected;
                view.Rect(x,r,33,25,on?blue:_dark?0xFF2C2D31:0xFFEBECEE,true);
                double tx=Math.Max(left,x);
                if(r-tx>28)view.Label(cue.Text,tx+7,38,r-tx-12,on?White:Text);
            }
        }
        if(ShowMotionLane && top<60)foreach(var layer in state.Layers)
            if(layer.Card!=null && layer.Start<=end && layer.Start+layer.Length>begin)
                view.Rect(X(layer.Start),X(layer.Start+layer.Length)-1,33,25,tint);
        if(ShowKeyLane)
        {
            var keys=KeyWindows();
            for(int i=FirstHintAfter(keys,begin);i<keys.Count && keys[i].Start<end;i++)
                view.Rect(X(keys[i].Start),X(keys[i].End)-1,KeyRow+2,22,0xFF424B62);
        }
        if(_attachLanes && !_hideOverlay)
        for(int row=FirstRow;row<LastRow;row++)
        {
            var lane=_overlayRows[row];
            double y=LaneTop+row*LaneStep+2;
            for(int i=lane.FirstVisible(begin);i<lane.Items.Count;i++)
            {
                var item=lane.Items[i];
                if(item.Start>=end)break;
                double x=Math.Max(left,X(item.Start)),r=Math.Max(x,X(Math.Min(state.Duration,item.Start+item.Length))-1);
                view.Rect(x,r,y,22,0xFF000000|LayerPaint(item.Kind),true);
                double tx=Math.Max(x,offset);
                if(r-tx>42)view.Label(LayerLabel(item),tx+7,y+4,r-tx-14,White);
            }
        }
        view.Commit();
    }
}

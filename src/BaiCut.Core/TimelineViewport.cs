namespace BaiCut.Core;

/// Media coordinates exclude the two fixed gutters. Input is in logical
/// pixels, time in 90 kHz ticks. DogSC 648c2d7 EditorTimelineZoomAnchor.
public readonly record struct TimelineViewport(double View, double Scale, double Offset)
{
    public const double MaxScale=4096;
    public double Width=>View*Scale;
    public double End=>Math.Max(0,Width-View);
    public static double Zoom(double scale)=>double.IsFinite(scale)?Math.Clamp(scale,1,MaxScale):1;
    public static double Wheel(double scale,double notches)=>
        Zoom(scale*Math.Pow(1.24,Math.Clamp(notches,-48,48)));
    public static double Slider(double scale)=>Math.Log2(Zoom(scale));
    public static double FromSlider(double value)=>Zoom(Math.Pow(2,value));

    public TimelineViewport Resize(double scale,double playheadFraction,double? pointer=null)
    {
        double next=Zoom(scale);
        double head=playheadFraction*Width-Offset;
        double anchor=pointer.HasValue?Math.Clamp(pointer.Value,0,View):head>=0 && head<=View?head:View/2;
        double offset=(Offset+anchor)*next/Scale-anchor;
        return new(View,next,Math.Clamp(offset,0,View*(next-1)));
    }

    public double Reveal(double fraction)
    {
        double x=Width*Math.Clamp(fraction,0,1);
        return Math.Clamp(x-View/2,0,End);
    }

    public static double EdgeSpeed(double x,double viewport)
    {
        if(viewport<4 || !double.IsFinite(x))return 0;
        double band=Math.Min(44,viewport*.2);
        double pressure=Math.Clamp((band-Math.Min(x,viewport-x))/band,0,1.25);
        return Math.Sign(x-viewport/2)*Math.Min(1650,Math.Max(320,viewport))*pressure*pressure;
    }

    // Pick the nearest insertion boundary in the sequence with the lifted
    // clip removed. The destination index matches EditSession.Move.
    public static (int Index,long Time) Slot(EditSnapshot state,int source,long proposed)
    {
        long removed=state.Clips[source].Length;
        long At(int index)=>index<=source ? state.At(index)
            : state.At(index)+state.Clips[index].Length-removed;
        int lo=0,hi=state.Clips.Count-1;
        while(lo<hi)
        {
            int mid=lo+(hi-lo)/2;
            long left=At(mid),right=At(mid+1);
            if(proposed-left>right-proposed)lo=mid+1;
            else hi=mid;
        }
        return (lo,At(lo));
    }

    public static long Time(double x,double width,long duration)=>
        width>0 && duration>0 && double.IsFinite(x)
            ? (long)Math.Round(Math.Clamp(x/width,0,1)*duration) : 0;
}

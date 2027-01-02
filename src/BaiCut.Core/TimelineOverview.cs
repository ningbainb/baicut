namespace BaiCut.Core;

// DogSC 648c2d7 EditorTimelineOverview. A 26-point minimum grip must
// still reach both ends of a timeline zoomed to a single frame.
public readonly record struct TimelineOverview(double Width,double Start,double Fraction)
{
    public enum Part { Outside, Left, Body, Right, Seek }
    public static TimelineOverview From(TimelineViewport view,double width)
    {
        double span=1/TimelineViewport.Zoom(view.Scale);
        return new(Math.Max(1,width),Math.Clamp(view.Offset/Math.Max(1,view.Width),0,1-span),span);
    }

    public double ThumbWidth=>Math.Min(Width,Math.Max(26,Width*Fraction));
    public double ThumbLeft=>Fraction>=1?0:(Width-ThumbWidth)*Start/(1-Fraction);
    public Part Hit(double x,bool seek=false)
    {
        if(seek)return Part.Seek;
        if(x<ThumbLeft-1 || x>ThumbLeft+ThumbWidth+1)return Part.Outside;
        if(x<=ThumbLeft+8)return Part.Left;
        if(x>=ThumbLeft+ThumbWidth-8)return Part.Right;
        return Fraction>=.9999?Part.Seek:Part.Body;
    }

    public double Pan(double delta)=>Math.Clamp(Start+delta*(1-Fraction)/Math.Max(1,Width-ThumbWidth),0,1-Fraction);
    public double Center(double x)=>Math.Clamp(x/Width-Fraction*.5,0,1-Fraction);

    public (double Start,double Scale) Resize(Part edge,double delta)
    {
        const double minimum=1/TimelineViewport.MaxScale;
        double begin=Start,end=Start+Fraction;
        if(edge==Part.Left)begin=Math.Clamp(Start+delta/Width,0,Math.Max(0,end-minimum));
        if(edge==Part.Right)end=Math.Clamp(end+delta/Width,Math.Min(1,Start+minimum),1);
        return (begin,1/Math.Max(minimum,end-begin));
    }
}

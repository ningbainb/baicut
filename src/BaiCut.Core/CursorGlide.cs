namespace BaiCut.Core;

// Port of DogSC RecorderCore/PointerGlide.swift (648c2d7, MIT). Fit once
// per deliberate reach. No dense 240 Hz path is needed for this mode.
internal sealed class CursorGlide
{
    private readonly record struct Stroke(long Start,long End,double X,double Y,double Dx,double Dy,
        double Bend,double Distance,double Lean);
    private readonly Stroke[] _strokes;

    internal CursorGlide(PointerSample[] points)
    {
        var strokes=new List<Stroke>();
        int start=0;
        for(int i=1;i<points.Length;i++)
        {
            var a=points[i-1];var b=points[i];
            long dt=b.Tick-a.Tick;
            bool skip=!a.Visible||!b.Visible||a.Dragging||b.Dragging||dt<=0||dt>10800||
                (dt>=4050 && (b.Hold||a.X==b.X&&a.Y==b.Y));
            if(!skip&&!b.Click&&a.Shape==b.Shape&&i+1<points.Length)continue;
            Fit(points,start,skip?i-1:i,strokes);
            start=i;
        }
        _strokes=strokes.ToArray();
    }

    private static void Fit(PointerSample[] points,int first,int last,List<Stroke> result)
    {
        if(last-first<2)return;
        var a=points[first];var b=points[last];
        if(a.Click||!a.Visible||!b.Visible||b.Tick-a.Tick is <16200 or >144000)return;
        double dx=b.X-a.X,dy=b.Y-a.Y,len=dx*dx+dy*dy;
        if(len<.14*.14)return;
        if(!b.Click && last+1<points.Length)
        {
            var next=points[last+1];
            if(!next.Visible||next.Dragging)return;
            double deltaX=next.X-b.X,deltaY=next.Y-b.Y;
            if(next.Tick-b.Tick<=10800 && !(next.Click && deltaX*deltaX+deltaY*deltaY<.012*.012))return;
        }
        double high=0,n=0,d=0;
        for(int i=first+1;i<last;i++)
        {
            double x=points[i].X-a.X,y=points[i].Y-a.Y;
            double along=(x*dx+y*dy)/len,across=(y*dx-x*dy)/len;
            if(along<high-.055||along>1.055||Math.Abs(across)>.18)return;
            high=Math.Max(high,along);
            double w=4*along*(1-along);
            n+=across*w;d+=w*w;
        }
        double heading=Math.Atan2(dx,-dy)+34*Math.PI/180;
        if(heading>Math.PI)heading-=2*Math.PI;
        double distance=Math.Sqrt(len);
        result.Add(new(a.Tick,b.Tick,a.X,a.Y,dx,dy,Math.Clamp(n/Math.Max(d,.001),-.10,.10),
            distance,-Math.Tanh(heading)*.235*Math.Min(1,distance/.26)));
    }

    internal (double X,double Y,double Angle) At(long time,PointerSample raw)
    {
        int lo=0,hi=_strokes.Length;
        while(lo<hi)
        {
            int mid=(lo+hi)/2;
            if(_strokes[mid].End<=time)lo=mid+1;else hi=mid;
        }
        if(lo==_strokes.Length||_strokes[lo].Start>time)return(raw.X,raw.Y,0);
        ref readonly var s=ref _strokes[lo];
        double t=(double)(time-s.Start)/(s.End-s.Start);
        double k=s.Distance>.2?FollowTrack.Bezier(.595,0,.003,1,t):FollowTrack.Bezier(.61,0,.124,1,t);
        double lean=4*k*(1-k),bend=s.Bend*lean;
        return(Math.Clamp(s.X+s.Dx*k-s.Dy*bend,0,1),Math.Clamp(s.Y+s.Dy*k+s.Dx*bend,0,1),s.Lean*lean);
    }
}

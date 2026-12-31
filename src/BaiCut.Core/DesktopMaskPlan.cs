namespace BaiCut.Core;

[Flags]
public enum DesktopParts { None=0,Files=1,Taskbar=2 }

public readonly record struct DesktopLayer(FrameRect Area,bool Taskbar);

public static class DesktopMaskPlan
{
    // Walk top to bottom. Each opaque surface claims only the pixels still
    // visible beneath the earlier windows. Coordinates may be negative.
    public static FrameRect[] Build(FrameRect region,CaptureSize canvas,IReadOnlyList<DesktopLayer> frontToBack,DesktopParts hide)
    {
        if(hide==DesktopParts.None)return [];
        var viewport=canvas.Fit(region.Width,region.Height);
        var free=new List<FrameRect>(24){region};
        var next=new List<FrameRect>(24);
        var masks=new List<FrameRect>(24);
        void Mask(FrameRect r)
        {
            int Scale(int n,int size,int target)=>(int)((long)n*target/size)&~1;
            int x=Scale(r.X-region.X,region.Width,viewport.Width);
            int y=Scale(r.Y-region.Y,region.Height,viewport.Height);
            int right=viewport.Width-Scale(region.X+region.Width-r.X-r.Width,region.Width,viewport.Width);
            int bottom=viewport.Height-Scale(region.Y+region.Height-r.Y-r.Height,region.Height,viewport.Height);
            if(right>x && bottom>y)masks.Add(new(viewport.X+x,viewport.Y+y,right-x,bottom-y));
        }
        foreach(var layer in frontToBack)
        {
            var a=layer.Area;
            if(a.Width<=0 || a.Height<=0)continue;
            next.Clear();
            foreach(var r in free)
            {
                int x=Math.Max(a.X,r.X),y=Math.Max(a.Y,r.Y);
                int right=Math.Min(a.X+a.Width,r.X+r.Width),bottom=Math.Min(a.Y+a.Height,r.Y+r.Height);
                if(right<=x || bottom<=y){next.Add(r);continue;}
                if(layer.Taskbar && (hide&DesktopParts.Taskbar)!=0)Mask(new(x,y,right-x,bottom-y));
                if(y>r.Y)next.Add(new(r.X,r.Y,r.Width,y-r.Y));
                if(bottom<r.Y+r.Height)next.Add(new(r.X,bottom,r.Width,r.Y+r.Height-bottom));
                if(x>r.X)next.Add(new(r.X,y,x-r.X,bottom-y));
                if(right<r.X+r.Width)next.Add(new(right,y,r.X+r.Width-right,bottom-y));
            }
            (free,next)=(next,free);
            if(free.Count==0)break;
            if(free.Count+masks.Count>384)throw new InvalidOperationException("窗口区域过于复杂，已暂停画面合成。");
        }
        if((hide&DesktopParts.Files)!=0)foreach(var r in free)Mask(r);
        return masks.ToArray();
    }
}

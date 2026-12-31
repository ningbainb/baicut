namespace BaiCut.Core;

public readonly record struct SoundMatch(long Advance,double Score);

// One 5 ms energy sample per channel pair. Positive means that the
// corresponding event occurs later in the inset file: advance that inset.
public static class AngleSync
{
    public const int Step=450,Window=8*90000,Limit=10*90000;
    private const int MinimumOverlap=240;

    public static SoundMatch? Match(float[] main,float[] angle,long nominal,CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();
        if(main.Length is <MinimumOverlap or >Window/Step || angle.Length is <MinimumOverlap or >(Window+Limit*2)/Step ||
            nominal is <0 or >Limit)return null;
        static float[] Pattern(float[] input)
        {
            var result=new float[input.Length];
            // Local changes survive a different microphone gain better than
            // comparing absolute levels. Keep a small sustained-energy term.
            float prior=0;
            for(int i=0;i<input.Length;i++)
            {
                float level=MathF.Log(1+100*Math.Clamp(input[i],0,1));
                result[i]=i==0?level*.15f:level*1.15f-prior;
                prior=level;
            }
            return result;
        }

        var a=Pattern(main);
        var b=Pattern(angle);
        int minimum=Math.Max(MinimumOverlap,(a.Length*3+4)/5);
        int first=(int)((nominal-Limit)/Step),last=(int)((nominal+Limit)/Step);
        var scores=new double[last-first+1];
        double best=0;int where=0;
        for(int lag=first;lag<=last;lag++)
        {
            if((lag&31)==0)token.ThrowIfCancellationRequested();
            int start=Math.Max(0,-lag),end=Math.Min(a.Length,b.Length-lag),n=end-start;
            if(n<minimum)continue;
            double x=0,y=0,xx=0,yy=0,xy=0;
            for(int i=start;i<end;i++)
            {
                double left=a[i],right=b[i+lag];
                x+=left;y+=right;xx+=left*left;yy+=right*right;xy+=left*right;
            }
            xx-=x*x/n; yy-=y*y/n;
            if(xx<.001*n || yy<.001*n)continue;
            double score=(xy-x*y/n)/Math.Sqrt(xx*yy);
            scores[lag-first]=score;
            if(score>best){best=score;where=lag;}
        }
        if(best<.62)return null;
        for(int i=0;i<scores.Length;i++)
            if(Math.Abs(i+first-where)>20 && scores[i]>best-.085)return null;
        return new(where*Step-nominal,Math.Min(1,best));
    }

    // Move the whole clip, trimming only out-of-bounds portions. For a
    // local correction, keep the existing placement and slip the source.
    public static LayerClip? Place(LayerClip layer,long advance,long duration,long available,long? split=null)
    {
        if(layer.Kind!=LayerType.Video && !layer.AudioOnly || advance is <-Limit or >Limit ||
           duration<=0 || available<=0 || layer.Start>=duration || layer.Offset>=available)return null;
        long end=Math.Min(duration,layer.Start+layer.Length);
        long start,offset;
        if(split is {} at)
        {
            if(at<layer.Start+EditSession.Minimum || at>end-EditSession.Minimum)return null;
            start=at;
            offset=layer.Offset+(at-layer.Start)+advance;
            if(offset<0)return null;
        }
        else
        {
            long planned=layer.Start-advance;
            start=Math.Max(0,planned);
            offset=layer.Offset+(start-planned);
            end=Math.Min(duration,planned+layer.Length);
        }
        long length=Math.Min(end-start,available-offset);
        return length<EditSession.Minimum ? null : layer with{Start=start,Offset=offset,Length=length};
    }
}

public sealed partial class EditSession
{
    public bool AlignLayer(LayerClip layer,long advance,long sourceLength,long? split=null)
    {
        if(advance==0 || !Current.Layers.Contains(layer) ||
            AngleSync.Place(layer,advance,Current.Duration,sourceLength,split) is not {} next)return false;
        if(split==null)return SetLayer(next);
        if(Current.Layers.Count>=2048)return false;
        var layers=Current.Layers.ToList();
        int i=layers.IndexOf(layer);
        layers[i]=layer with { Length=split.Value-layer.Start };
        layers.Insert(i+1,next with {Id=Guid.NewGuid(),SharedSource=layer.MediaId});
        return Apply(Current.Clips,Selected,layers:layers);
    }
}

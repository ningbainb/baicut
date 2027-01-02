namespace BaiCut.Core;

// ITU-R BS.1770 K weighting at 48 kHz, stereo. Thresholds and calibration
// follow DogSC AudioLoudnessAnalyzer (MIT). No PCM is retained between hops.
public sealed class LoudnessMeter
{
    private struct Filter
    {
        private double _x1,_x2,_y1,_y2;
        internal double Step(double x,double a,double b,double c,double d,double e)
        {
            var y=a*x+b*_x1+c*_x2-d*_y1-e*_y2;
            _x2=_x1;_x1=x;_y2=_y1;_y1=y;
            return y;
        }
    }
    private readonly Filter[] _shelf=new Filter[2],_high=new Filter[2];
    private readonly List<double> _energy=[];
    private int _samples;
    private double _sum;
    public void Add(ReadOnlySpan<float> interleavedPcm16)
    {
        foreach(var raw in interleavedPcm16)
        {
            int channel=_samples&1;
            var x=_shelf[channel].Step(raw/32768d,1.53512485958697,-2.69169618940638,1.19839281085285,-1.69065929318241,.73248077421585);
            var y=_high[channel].Step(x,1,-2,1,-1.99004745483398,.99007225036621);
            _sum+=y*y;
            if(++_samples==9600){_energy.Add(_sum/4800);_sum=0;_samples=0;}
        }
    }

    public double Gain(bool system=false)=>Gain(_energy,system);
    public static double Gain(IReadOnlyList<double> hops,bool system)
    {
        if(hops.Count<11)return 1;
        double Energy(double lufs)=>Math.Pow(10,(lufs+.691)/10);
        double floor=system?-48:-42;
        double Average(double threshold,out int audible)
        {
            double sum=0;int n=0;audible=0;
            double quiet=Energy(floor);
            for(int i=3;i<hops.Count;i++)
            {
                double e=(hops[i]+hops[i-1]+hops[i-2]+hops[i-3])*.25;
                if(!double.IsFinite(e)||e<threshold)continue;
                if(e>=quiet)audible++;
                sum+=e;n++;
            }
            return n>0?sum/n:0;
        }
        double abs=Energy(-70);
        double mean=Average(abs,out int live);
        if(live<8)return 1;
        double gated=Average(Math.Max(abs,mean*.1),out _);
        if(gated<Energy(floor))return 1;
        double loudness=10*Math.Log10(gated)-.691;
        return Math.Pow(10,Math.Clamp(-16-loudness,0,system?24:14)/20);
    }

    public static float Limit(float value)
    {
        float x=Math.Abs(value);
        if(x<=.9f)return value;
        return MathF.CopySign(.9f+.1f*MathF.Tanh((x-.9f)*10),value);
    }
}

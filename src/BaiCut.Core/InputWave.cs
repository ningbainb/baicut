namespace BaiCut.Core;

/// Same 2.2 s history and geometry as DogSC RecorderLevelWave.
/// Only the UI clock owns the circular history. No samples leave the input tap.
public sealed class InputWave
{
    public const int Count=44, IntervalMs=50;
    private readonly float[] _values=new float[Count];
    private int _next;
    public float this[int index]=>_values[(_next+index)%Count];
    public void Push(float value)
    {
        _values[_next]=float.IsFinite(value)?Math.Clamp(value,0,1):0;
        _next=(_next+1)%Count;
    }
    public static double Height(float value)=>Math.Max(2.5,40*Math.Min(1,value*1.5));
    public static float Sample(ReadOnlySpan<short> pcm)
    {
        if(pcm.IsEmpty)return 0;
        long energy=0;
        foreach(int point in pcm)energy+=point*point;
        // A compressed dB range keeps quiet speech visible without amplifying silence.
        return energy==0?0:(float)Math.Clamp(1+10*Math.Log10(energy/(double)pcm.Length/(32768d*32768))/54,0,1);
    }
}

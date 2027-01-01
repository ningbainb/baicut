namespace BaiCut.Core;

/// A single bounded mono window. The real-time producer never waits for
/// recognition. Superseded samples are used for neither edits nor playback.
public sealed class SpeechWindow
{
    public const int Rate=16000,Capacity=4*Rate;
    private readonly float[] _samples=new float[Capacity];
    private int _index,_ready,_pending,_epoch=-1,_carry,_sum;
    public void PushStereo48(ReadOnlySpan<short> input,int epoch)
    {
        if(epoch<0 || !Monitor.TryEnter(_samples))return;
        try
        {
            if(_epoch!=epoch){_index=_ready=_pending=_carry=_sum=0;_epoch=epoch;}
            // Three 48 kHz stereo frames for one 16 kHz mono sample.
            foreach(var x in input)
            {
                _sum+=x;
                if(++_carry<6)continue;
                _samples[_index]=_sum/(6f*32768);
                if(++_index==Capacity)_index=0;
                _sum=_carry=0;
                if(_ready<Capacity)_ready++;
                if(_pending<Capacity)_pending++;
            }
        }
        finally{Monitor.Exit(_samples);}
    }

    public bool Take(Span<float> work,int epoch)
    {
        if(epoch<0 || work.Length!=Capacity)return false;
        int unseen;
        lock(_samples)
        {
            if(_epoch!=epoch || _ready<Rate || _pending<Rate/2)return false;
            unseen=_pending;
            _pending=0;
            if(_ready==Capacity)_samples.AsSpan(_index).CopyTo(work);
            else work[..(Capacity-_index)].Clear();
            _samples.AsSpan(0,_index).CopyTo(work[(Capacity-_index)..]);
        }
        // Inference can take longer than a second under load. Check all new
        // samples once, including speech followed by a long pause. Keep the
        // noise floor independent of the length of that pause.
        double sum=0;
        foreach(float value in work[(Capacity-unseen)..])sum+=value*value;
        return sum>Math.Min(unseen,Rate)*.003*.003;
    }
}

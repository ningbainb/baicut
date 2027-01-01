namespace BaiCut.Core;

// Pace only the lightweight preview. Keep phase across uneven USB delivery
// instead of measuring a fixed dead time from the most recent callback.
public sealed class CameraCadence
{
    private long _due;
    public bool Take(long now,long frequency)
    {
        long step=Math.Max(1,(frequency+15)/30);
        while(true)
        {
            long next=Interlocked.Read(ref _due);
            if(next!=0 && now<next-step*45/100)return false;
            long basis=next==0||now-next>step/2?now:next;
            if(Interlocked.CompareExchange(ref _due,basis+step,next)==next)return true;
        }
    }
}

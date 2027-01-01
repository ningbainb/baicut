using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;

namespace BaiCut.Media.Windows;

// Wait for a playhead, a capture frame or cancellation. No global timer
// period changes. The ordinary event is sufficient on older drivers.
internal sealed class PresentationTimer : WaitHandle
{
    private const uint HighResolution=2,ModifyAndWait=0x00100002;
    [DllImport("kernel32.dll",ExactSpelling=true)]
    private static extern SafeWaitHandle CreateWaitableTimerExW(nint attributes,nint name,uint flags,uint access);
    [DllImport("kernel32.dll",ExactSpelling=true)]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWaitableTimer(SafeWaitHandle timer,ref long dueTime,int period,nint routine,nint data,bool resume);

    private readonly WaitHandle _signal;
    private readonly WaitHandle[] _handles;
    internal PresentationTimer(WaitHandle signal)
    {
        SafeWaitHandle=CreateWaitableTimerExW(0,0,HighResolution,ModifyAndWait);
        _signal=signal;
        _handles=[signal,this];
    }

    internal void Until(double milliseconds)=>Signaled(Math.Clamp(milliseconds,.35,40));

    internal bool Signaled(double milliseconds)
    {
        if(milliseconds<=0)return _signal.WaitOne(0);
        long relative=-(long)(milliseconds*TimeSpan.TicksPerMillisecond);
        if(!SafeWaitHandle.IsInvalid && SetWaitableTimer(SafeWaitHandle,ref relative,0,0,0,false))
            return WaitAny(_handles)==0;
        return _signal.WaitOne((int)Math.Ceiling(milliseconds));
    }
}

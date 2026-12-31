using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;

namespace BaiCut.Media.Windows;

// Wait on a local high-resolution timer or a new playhead. No global timer
// period changes. The ordinary event is sufficient on older drivers.
internal sealed class PresentationTimer : WaitHandle
{
    private const uint HighResolution=2,ModifyAndWait=0x00100002;
    [DllImport("kernel32.dll",ExactSpelling=true)]
    private static extern SafeWaitHandle CreateWaitableTimerExW(nint attributes,nint name,uint flags,uint access);
    [DllImport("kernel32.dll",ExactSpelling=true)]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWaitableTimer(SafeWaitHandle timer,ref long dueTime,int period,nint routine,nint data,bool resume);

    private readonly AutoResetEvent _signal;
    private readonly WaitHandle[] _handles;
    internal PresentationTimer(AutoResetEvent signal)
    {
        SafeWaitHandle=CreateWaitableTimerExW(0,0,HighResolution,ModifyAndWait);
        _signal=signal;
        _handles=[signal,this];
    }

    internal void Until(double milliseconds)
    {
        milliseconds=Math.Clamp(milliseconds,.35,40);
        long relative=-(long)(milliseconds*TimeSpan.TicksPerMillisecond);
        if(!SafeWaitHandle.IsInvalid && SetWaitableTimer(SafeWaitHandle,ref relative,0,0,0,false))
            WaitAny(_handles);
        else _signal.WaitOne((int)Math.Ceiling(milliseconds));
    }
}

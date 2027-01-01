using System.Runtime.InteropServices;

namespace BaiCut.Media.Windows;

// A process-local thread registration and a session-local presence marker.
// Separate recorder and editor processes cooperate without sharing any media.
internal sealed class CaptureActivity : IDisposable
{
    private const string Marker=@"Local\BaiCut.ActiveCapture.v1";
    private readonly EventWaitHandle? _marker;
    private readonly nint _mmcss;
    private bool _pressure;
    private readonly BaiCut.Core.CaptureLoad _load=new();

    public void Observe(long events,int queued,int misses)
    {
        bool busy=_load.Update(Environment.TickCount64,events,queued,misses);
        if (_marker==null || busy==_pressure) return;
        if (busy) _marker.Set(); else _marker.Reset();
        _pressure=busy;
    }

    [DllImport("avrt.dll",EntryPoint="AvSetMmThreadCharacteristicsW",CharSet=CharSet.Unicode,ExactSpelling=true)]
    private static extern nint Register(string task,ref uint index);
    [DllImport("avrt.dll",EntryPoint="AvRevertMmThreadCharacteristics",ExactSpelling=true)]
    private static extern bool Revert(nint handle);

    // A device-only take also participates in scheduling, but its callbacks
    // move between threads and must not register the UI thread with MMCSS.
    internal static EventWaitHandle? Announce()
    {
        try {return new EventWaitHandle(false,EventResetMode.ManualReset,Marker);}
        catch(Exception e)when(e is IOException or UnauthorizedAccessException or WaitHandleCannotBeOpenedException){return null;}
    }

    public CaptureActivity()
    {
        _marker=Announce();
        uint index=0;
        try {_mmcss=Register("Capture",ref index);}
        catch(Exception e)when(e is DllNotFoundException or EntryPointNotFoundException){}
    }

    public static bool Active => Read(out _);
    internal static bool Read(out bool pressure)
    {
        pressure=false;
        try
        {
            if (!EventWaitHandle.TryOpenExisting(Marker,out var marker)) return false;
            using (marker) pressure=marker.WaitOne(0);
            return true;
        }
        catch(Exception e)when(e is IOException or UnauthorizedAccessException or WaitHandleCannotBeOpenedException){return false;}
    }

    public void Dispose()
    {
        if(_mmcss!=0)Revert(_mmcss);
        if (_pressure) _marker?.Reset();
        _marker?.Dispose();
    }
}

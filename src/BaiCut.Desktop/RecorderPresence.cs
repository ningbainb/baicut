using System.Runtime.InteropServices;
using BaiCut.Core;

namespace BaiCut.Desktop;

internal sealed partial class RecorderWindow
{
    [DllImport("user32.dll",EntryPoint="GetWindowLongPtrW")]
    private static extern nint WindowStyle(nint window,int index);
    [DllImport("user32.dll")]
    private static extern bool GetWindowDisplayAffinity(nint window,out uint affinity);
    [DllImport("dwmapi.dll")]
    private static extern int DwmFlush();
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    private static extern int MessageBox(nint owner,string text,string caption,uint flags);

    private bool InCapture => !_closing && Phase is RecorderPhase.Starting or RecorderPhase.Live or RecorderPhase.Paused;
    private long _checkBarAt;
    private bool _recoveringBar;

    private bool ExcludeRecordingBar()
    {
        bool Apply()=>Native.SetWindowDisplayAffinity(_hwnd,0x11) &&
            GetWindowDisplayAffinity(_hwnd,out uint value) && value==0x11;
        if(Apply())return true;
        // A region picker may have just restored the host. Wait one composition
        // cycle only on failure, and finish this before creating the capture.
        DwmFlush();
        if(Apply())return true;
        Native.SetWindowDisplayAffinity(_hwnd,0);
        return false;
    }

    private void EnsureRecordingBar(bool force=false)
    {
        if(!InCapture || _recoveringBar || _dragging)return;
        long now=Environment.TickCount64;
        if(!force && now<_checkBarAt)return;
        _checkBarAt=now+450;
        if(_screenCapture && _bubble is {Protected:false})BubbleFailed();
        if(_screenCapture && _prompt is {IsShowing:true} helper && !helper.Protected())
        {
            helper.Suspend();
            _promptBlocked=true;
            DispatcherQueue.TryEnqueue(()=>{if(InCapture && _promptBlocked)Toast(Ui("提词器已隐藏，无法确认排除捕获"));});
        }
        bool minimized=Native.IsIconic(_hwnd);
        bool hidden=!Native.IsWindowVisible(_hwnd);
        bool top=(WindowStyle(_hwnd,-20).ToInt64()&8)!=0;
        if(!force && !hidden && !minimized && top)return;
        _recoveringBar=true;
        try
        {
            // SW_SHOWNOACTIVATE and HWND_TOPMOST. Never steal focus from the recorded app.
            if(minimized)Native.ShowWindow(_hwnd,4);
            Native.SetWindowPos(_hwnd,-1,0,0,0,0,0x0253);
            if(hidden || minimized)
            {
                CancelMorph();
                _root.RenderTransform=null;
                AppWindow.MoveAndResize(_to);
                _outline=null;
                ShapeWindow(_to);
                if(Program.Inspect!=null) Program.Trace("Recording bar recovered");
            }
        }
        finally { _recoveringBar=false; }
    }
}

using BaiCut.Core;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    // A launch from the recorder has no timeline yet. Build just a camera
    // setup page, then create the editor only for a completed take.
    private readonly bool _studioOnly;
    private bool _leavingStudio;
    private string? _studioNotice, _studioResult;
    private TaskCompletionSource<ContentDialogResult>? _studioChoice;

    internal void ShowStudio(bool deviceMode, StudioRequest initial, Action<string> openSaved)
    {
        if (!_studioOnly) throw new InvalidOperationException();
        Title=initial.Phone ? Ui("BaiCut · 手机采集") : deviceMode ? Ui("BaiCut · 录制外接设备") : Ui("BaiCut · 摄像头口播");
        var work=Native.WorkArea(0);
        var dpi=Native.GetDpiForWindow(_hwnd)/96d;
        int width=Math.Min((int)(494*dpi), (int)(work.Width*.96));
        int height=Math.Min((int)(810*dpi), (int)(work.Height*.93));
        int x=work.Left+(work.Width-width)/2, y=work.Top+(work.Height-height)/2;
        if(Program.Inspect!=null){ x=-5000;y=-3200; }
        AppWindow.MoveAndResize(new RectInt32(x,y,width,height));
        if(AppWindow.Presenter is OverlappedPresenter frame)
        {
            frame.IsMaximizable=false;
            frame.PreferredMinimumWidth=Math.Min(width,(int)(454*dpi));
            frame.PreferredMinimumHeight=Math.Min(height,(int)(420*dpi));
        }
        var loading=Rail(12,true);
        loading.VerticalAlignment=VerticalAlignment.Center;
        loading.HorizontalAlignment=HorizontalAlignment.Center;
        loading.Children.Add(new ProgressRing{IsActive=true,Width=26,Height=26,Foreground=ColorOf(Blue)});
        loading.Children.Add(Copy(Ui("正在读取输入设备…"),13,Sub));
        _root.Children.Add(loading);

        AppWindow.Closing+=(_,e)=>
        {
            if (_allowClose) return;
            e.Cancel=true;
            _leavingStudio=true;
            _studioChoice?.TrySetResult(ContentDialogResult.None);
            _talking?.Hide();
            _exportCancel?.Cancel();
        };
        Closed+=(_,_)=>_closed=true;
        _root.Loaded+=ReadyForStudio;
        Activate();

        void ReadyForStudio(object sender,RoutedEventArgs args)
        {
            _root.Loaded-=ReadyForStudio;
            DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low,()=>_=LaunchAsync());
        }

        async Task LaunchAsync()
        {
            try
            {
                while (!_closed && !_leavingStudio)
                {
                    if (!_root.IsLoaded || _root.XamlRoot==null)
                        throw new InvalidOperationException(Ui("口播窗口尚未加载完成。"));
                    _studioNotice=null;
                    _studioResult=null;
                    await RecordCamera(deviceMode,initial);
                    if (_studioResult is { } path)
                    {
                        openSaved(path);
                        break;
                    }
                    if (_leavingStudio || _studioNotice==null) break;
                    if (Program.Inspect!=null) throw new InvalidOperationException(_studioNotice);
                    if (!await ShowStudioError(_studioNotice)) break;
                    initial=initial with {Audio=false,Input=null,Camera=initial.Phone?initial.Camera:null};
                }
            }
            catch(Exception error) {Program.Failure(error);}
            finally
            {
                _allowClose=true;
                if (!_closed) Close();
            }
        }
    }

    private async Task<bool> ShowStudioError(string message)
    {
        var detail=Copy(message,14,Text);
        detail.TextWrapping=TextWrapping.Wrap;
        var page=Rail(14,true);
        page.Width=362;
        page.VerticalAlignment=VerticalAlignment.Center;
        page.Children.Add(detail);
        return await StudioPage(page,Ui("重新检测"),()=>{})==ContentDialogResult.Primary;
    }

    private async Task<ContentDialogResult> StudioPage(FrameworkElement body, string action, Action ready)
    {
        if(_leavingStudio || _closed) return ContentDialogResult.None;
        var exit=_studioChoice=new(TaskCreationOptions.RunContinuationsAsynchronously);
        var page=Matrix([-1],[-1,1,66]);
        var scroller=Put(page,new ScrollViewer
        {
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
            Content=body,Padding=new Thickness(8,16,8,12)
        });
        body.HorizontalAlignment=HorizontalAlignment.Center;
        Put(page,new Border{Background=ColorOf(Faint)},0,1);
        var row=Put(page,Matrix([-1,10,-1]),0,2);
        row.Width=404;
        var back=Put(row,Word(Ui("取消"),Ui("取消"),()=>exit.TrySetResult(ContentDialogResult.None),0,height:36,fill:Well));
        var start=Put(row,Word(action,action,()=>exit.TrySetResult(ContentDialogResult.Primary),0,primary:true,height:36),2);
        start.IsEnabled=false;
        var attached=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        scroller.Loaded+=(_,_)=>attached.TrySetResult();
        _root.Children.Clear();
        _root.Children.Add(page);
        try
        {
            await Task.WhenAny(attached.Task,exit.Task);
            if(!exit.Task.IsCompleted && !_leavingStudio)
            {
                if(!scroller.IsLoaded || scroller.XamlRoot==null)throw new InvalidOperationException(Ui("口播控件尚未加载。"));
                ready();
                start.IsEnabled=Program.Inspect==null;
                Program.Trace("Studio setup ready; attached root, no editor.");
            }
            return await exit.Task;
        }
        finally
        {
            start.IsEnabled=back.IsEnabled=false;
            _studioChoice=null;
            scroller.Content=null;
            _root.Children.Clear();
        }
    }

    private static string StudioError(Exception error,bool recording,bool device)
    {
        string kind=device?Ui("视频设备"):Ui("摄像头");
        string cause=error switch
        {
            UnauthorizedAccessException when recording => Ui("请检查 Windows 的相机和麦克风访问权限，以及保存目录的写入权限。"),
            UnauthorizedAccessException => Ui("系统拒绝访问设备，请检查 Windows 隐私和安全性设置。"),
            IOException => Ui("请检查保存目录和磁盘空间。")+error.Message,
            NotSupportedException => error.Message,
            TimeoutException => Ui("输入设备没有及时响应，请关闭占用设备的应用后重试。"),
            _ when error.Message.Contains("XamlRoot",StringComparison.OrdinalIgnoreCase) => Ui("窗口未能完成初始化，请重开口播窗口。"),
            _ => error.Message
        };
        return (recording ? kind+Ui("录制未完成。") : Ui("无法打开")+kind+Ui("设置。"))+cause;
    }
}

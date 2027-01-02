using System.Diagnostics;
using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Media.Playback;
using Windows.Devices.Enumeration;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private ContentDialog? _talking;

    private async Task RecordCamera(bool deviceMode = false,StudioRequest? initial=null)
    {
        if (_dialog || _closed || _loading || Program.Inspect != null && Program.StudioMode==0) return;
        if (!_studioOnly) PausePlayback();
        _dialog = true;
        bool recording=false;
        string? result = null;
        try
        {
            string folder=RecorderSettings.Load().Folder;
            var plan=await PrepareStudio(deviceMode,initial??new StudioRequest(FullHd:deviceMode),null,true);
            if (Program.Inspect!=null) return;
            while(!_closed && plan!=null)
            {
                var request=plan.Settings;
                string video=request.Camera!;
                string? input=request.Input;
                recording=true;
                var takeStart=DateTimeOffset.Now;
                var take=await RecordStudioTake(folder,video,input,request.FullHd,deviceMode,
                    request.Mirror,plan.Follow,plan.Store,request.Codec,plan.Start);
                if(take.Path==null)return;
                if(take.Action!=TakeEnd.Save)
                {
                    try {await Task.Run(()=>TakeArchive.ArchiveCamera(take.Path));}
                    catch(Exception){Notify(Ui("无法移入 BaiCut 回收站，原片保留在保存目录。"));return;}
                    if(take.Action==TakeEnd.Discard)
                    {
                        Notify(Ui("本次录制已移入 BaiCut 回收站。"));
                        if(_closed)return;
                        // Discard returns to the original cue, with both devices off.
                        // A retake below instead keeps the exact original endpoints.
                        recording=false;
                        plan=await PrepareStudio(deviceMode,request with {Audio=false},plan.Start,plan.AllowFollow);
                        continue;
                    }
                    if(_closed)return;
                    var current=await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture);
                    if(!current.Any(x=>x.Id==video) || input!=null &&
                        !(await DeviceInformation.FindAllAsync(DeviceClass.AudioCapture)).Any(x=>x.Id==input))
                    {Notify(Ui("设备已断开，未重录。上一条已放入 BaiCut 回收站。"));return;}
                    continue;
                }
                result=take.Path;
                if(!string.IsNullOrEmpty(request.Title))
                {
                    try {result=await Task.Run(()=>TakeArchive.NameCamera(take.Path,request.Title));}
                    catch(Exception){Notify(Ui("自定义名称不可用，已保留录制原名。"));}
                }
                if(!_closed && request.Beauty)
                    result=await FinishPortrait(result,request.Codec);
                if(result!=null)
                {
                    string key=_project!=null?AppStorage.StorePath(_project):Environment.GetEnvironmentVariable(BoardStore.Launch)??"";
                    var media=new BoardMedia(AppStorage.StorePath(result),Path.GetFileNameWithoutExtension(result),BoardKind.Recording,0,takeStart);
                    try{await Task.Run(()=>BoardStore.Change(db=>db.Add(BoardStore.Project(key)?key:"",media)));}
                    catch(Exception){Notify(Ui("录制已保存，未能更新创作板。"));}
                }
                break;
            }
        }
        catch (OperationCanceledException) { Notify(Ui("已取消摄像头录制。")); }
        catch (Exception ex)
        {
            Program.Trace(ex.ToString());
            Notify(StudioError(ex,recording,deviceMode));
        }
        finally { _dialog = false; _talking = null; }
        if (_studioOnly) _studioResult=result;
        else if (result != null && !_closed) await ImportMany([result]);
    }

    private async Task<(string? Path,TakeEnd Action)> RecordStudioTake(string folder,string video,string? input,
        bool fullHd,bool deviceMode,bool mirror,bool follow,PrompterStore store,CaptureCodec codec,PrompterScript.Position? anchor)
    {
        var view = Rail(10, true);
        view.Width = 404;
        var label = Copy(Ui("正在开启摄像头…"), 13, 0xB5353C, 600);
        var top = Matrix([-1],[30,224]);
        Put(top,label);
        var preview=Put(top,new MediaPlayerElement { AreTransportControlsEnabled=false,Width=396,Height=222,IsHitTestVisible=false,Stretch=Microsoft.UI.Xaml.Media.Stretch.Uniform },0,1);
        if(mirror)
        {
            preview.RenderTransformOrigin=new Windows.Foundation.Point(.5,.5);
            preview.RenderTransform=new Microsoft.UI.Xaml.Media.ScaleTransform{ScaleX=-1};
        }
        view.Children.Add(top);
        CameraPrompt? read=null;
        if(!deviceMode || store.Draft.Open)
        {
            read=new CameraPrompt(top,view,store,!deviceMode && follow && input!=null,
                visible:deviceMode || store.Draft.StudioOpen,start:anchor);
            if(!deviceMode)read.VisibilityChanged+=on=>store.Change(store.Draft with {CameraEnabled=on});
        }
        var pause=Word(Ui("暂停录制"),Ui("暂停录制"),()=>{},0,fill:Paper);
        pause.IsEnabled=false;
        view.Children.Add(pause);
        var dialog=new ContentDialog
        {
            XamlRoot=_root.XamlRoot,Title=deviceMode?Ui("外接设备"):Ui("摄像头口播"),CloseButtonText=Ui("停止并保存"),
            Content=new ScrollViewer{Content=view,MaxHeight=Math.Max(220,_root.ActualHeight-208),
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}
        };
        TakeEnd outcome=TakeEnd.Save;
        var actions=StudioTakeActions(view,dialog,next=>outcome=next);
        _talking = dialog;
        var visible = dialog.ShowAsync();
        using var devicePreview = new MediaPlayer { AutoPlay = false, IsMuted = true, RealTimePlayback=true };
        devicePreview.CommandManager.IsEnabled=false;
        using var timer = new TimerScope(DispatcherQueue.CreateTimer());
        await using var camera = new DeviceTake();
        Windows.Media.Core.MediaSource? liveSource = null;
        bool stopped = false;
        dialog.Closing += (_, _) => {stopped=true;read?.Stop();};
        try
        {
            await camera.Start(folder,true,input!=null,()=>stopped,video,input,fullHd,codec,mirror,
                preferRate:!deviceMode&&RecorderSettings.Load().PreferCameraRate);
            var elapsed = Stopwatch.StartNew();
            if (!stopped)
            {
                bool paused=false;
                pause.IsEnabled=true;
                pause.Click+=async (_,_) =>
                {
                    if(stopped || !pause.IsEnabled)return;
                    pause.IsEnabled=false;
                    if(!paused)read?.RecordingPaused(true);
                    await camera.SetPaused(!paused);
                    if(stopped)return;
                    if(camera.Failure!=null){dialog.Hide();return;}
                    paused=!paused;
                    if(paused)elapsed.Stop();else elapsed.Start();
                    read?.RecordingPaused(paused);
                    string caption=paused?Ui("继续录制"):Ui("暂停录制");
                    pause.Content=Copy(caption,12.5,Text,580);
                    Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(pause,caption);
                    ToolTipService.SetToolTip(pause,caption);
                    pause.IsEnabled=true;
                };
                try
                {
                    liveSource = camera.Preview();
                    if (liveSource != null)
                    {
                        preview.SetMediaPlayer(devicePreview);
                        devicePreview.Source = liveSource;
                        devicePreview.Play();
                    }
                    else preview.Visibility = Visibility.Collapsed;
                }
                catch (Exception) { preview.Visibility = Visibility.Collapsed; }
                actions.IsHitTestVisible=true;
                actions.Opacity=1;
                foreach(var button in actions.Children.OfType<Button>())button.IsEnabled=true;
                read?.Start(camera);
                timer.Clock.Interval = TimeSpan.FromMilliseconds(125);
                timer.Clock.Tick += (_, _) =>
                {
                    if (stopped) return;
                    label.Text = (paused?Ui("Ⅱ 已暂停   "):deviceMode ? Ui("● 设备   ") : input!=null ? Ui("● 摄像头与麦克风  ") : Ui("● 摄像头  ")) + Stamp(EditSession.Ticks(elapsed.Elapsed));
                    if (camera.Failure != null) { dialog.Hide(); return; }
                };
                timer.Clock.Start();
            }
            await visible;
            timer.Clock.Stop();
            devicePreview.Pause();
            devicePreview.Source = null;
            preview.SetMediaPlayer(null);
            var path=await camera.Stop(true);
            if(read!=null)await read.Released;
            if(camera.Failure!=null)
            {
                Notify(Ui("摄像头录制中断，请核对已保存的内容。"));
                return (path,TakeEnd.Save);
            }
            if(camera.DroppedFrames>0)Notify(UiF($"摄像头队列丢弃 {camera.DroppedFrames} 帧。"));
            return (path,outcome);
        }
        finally
        {
            timer.Clock.Stop();
            read?.Stop();
            _talking = null;
            if (!stopped) dialog.Hide();
            liveSource?.Dispose();
        }
    }

    private Grid StudioTakeActions(StackPanel view,ContentDialog owner,Action<TakeEnd> choose)
    {
        var bar=Matrix([-1,8,-1]);
        var confirm=Rail(6,true);
        confirm.Visibility=Visibility.Collapsed;
        void Ask(TakeEnd action)
        {
            if(_closed || owner!=_talking || bar.Visibility!=Visibility.Visible)return;
            bar.Visibility=Visibility.Collapsed;
            confirm.Children.Clear();
            bool restart=action==TakeEnd.Restart;
            var warning=Copy(restart?Ui("当前片段会移入 BaiCut 回收站，再用原设备重新录制。"):Ui("当前片段会移入保存目录下的 BaiCut 回收站。"),12,Sub);
            warning.TextWrapping=TextWrapping.Wrap;
            confirm.Children.Add(warning);
            Pair(confirm,Ui("取消"),restart?Ui("确认重录"):Ui("移到回收站"),()=>
            {
                confirm.Visibility=Visibility.Collapsed;bar.Visibility=Visibility.Visible;
            },()=>
            {
                if(_closed || owner!=_talking || confirm.Visibility!=Visibility.Visible)return;
                confirm.Visibility=Visibility.Collapsed;
                choose(action);
                owner.Hide();
            });
            confirm.Visibility=Visibility.Visible;
        }
        Put(bar,Word(Ui("重新录制…"),Ui("使用原设备重新录制"),()=>Ask(TakeEnd.Restart),0,"\uE72C",fill:Paper)).IsEnabled=false;
        Put(bar,Word(Ui("丢弃这次录制…"),Ui("将当前片段移入回收站"),()=>Ask(TakeEnd.Discard),0,"\uE74D",fill:Paper),2).IsEnabled=false;
        bar.IsHitTestVisible=false;bar.Opacity=.45;
        view.Children.Add(bar);
        view.Children.Add(confirm);
        return bar;
    }

    private async Task<string> FinishPortrait(string original,CaptureCodec codec)
    {
        using var stop = new CancellationTokenSource();
        _exportCancel = stop;
        var meter = new ProgressBar { Width = 320, Minimum = 0, Maximum = 100, Foreground = ColorOf(Blue) };
        var dialog = new ContentDialog { XamlRoot = _root.XamlRoot, Title = Ui("处理口播镜头"), Content = meter, CloseButtonText = Ui("使用原片") };
        bool done = false;
        dialog.Closing += (_, _) => { if (!done) stop.Cancel(); };
        try
        {
            var shown = dialog.ShowAsync();
            try
            {
                var raw = await VideoAsset.Load(original);
                var clip = new EditClip(Guid.NewGuid(), raw.Id, 0, raw.Duration);
                return await ClipRenderer.Render(raw, clip, new(ClipEffect.Beauty),
                    Path.GetDirectoryName(original)!, new Progress<double>(v => meter.Value = v), stop.Token,codec);
            }
            finally { done = true; dialog.Hide(); await shown; }
        }
        catch (OperationCanceledException) { return original; }
        catch (Exception ex) { Notify(Ui("口播已录制，效果处理失败，已保留原片。") + ex.Message); return original; }
        finally { _exportCancel = null; }
    }

    private sealed class TimerScope(Microsoft.UI.Dispatching.DispatcherQueueTimer timer) : IDisposable
    {
        public Microsoft.UI.Dispatching.DispatcherQueueTimer Clock => timer;
        public void Dispose() => Clock.Stop();
    }
}

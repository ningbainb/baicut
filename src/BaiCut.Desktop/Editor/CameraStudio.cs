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
        if (_dialog || _closed || _loading || Program.Inspect != null) return;
        PausePlayback();
        _dialog = true;
        string? result = null;
        try
        {
            var request=initial??new StudioRequest();
            var panel = Rail(10, true);
            panel.Width = 404;
            // Device enumeration starts only after the user explicitly opens this sheet.
            var cameras = await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture);
            if (_closed) return;
            if (cameras.Count == 0) { Notify(deviceMode ? "未找到视频采集卡或摄像头。也可以选择投屏软件的窗口。" : "未检测到摄像头。"); return; }
            var inputs = await DeviceInformation.FindAllAsync(DeviceClass.AudioCapture);
            int cameraIndex=Array.FindIndex(cameras.ToArray(),x=>x.Id==request.Camera);
            int audioIndex=Array.FindIndex(inputs.ToArray(),x=>x.Id==request.Input);
            if((request.Camera!=null && cameraIndex<0) || (request.Audio && request.Input!=null && audioIndex<0))
            {
                Notify("已选设备不在线，请在录制条重新选择。");
                return;
            }
            var choose = SelectBox(deviceMode ? "视频输入 · 摄像头或 UVC 采集卡" : "摄像头", cameras.Select(x => x.Name).ToArray(),Math.Max(0,cameraIndex));
            var resolution = SelectBox("录制清晰度", ["720p", "1080p"],request.FullHd || (deviceMode && initial==null)?1:0);
            var channels = SelectBox("音频输入", ["默认麦克风", .. inputs.Select(x => x.Name)],audioIndex+1);
            channels.Visibility = request.Audio?Visibility.Visible:Visibility.Collapsed;
            panel.Children.Add(choose); panel.Children.Add(resolution);
            var store=new PrompterStore(DispatcherQueue);
            store.SaveFailed+=()=>{if(!_closed)Notify("提词器文稿未保存，请检查数据目录。");};
            var script = new TextBox
            {
                Text = deviceMode?"":store.Draft.Text,
                Height = 110,
                MaxLength = PrompterDraft.TextLimit,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                Header = "提词器文稿 · 与录制条共用，保存在本机",
                PlaceholderText = "输入讲稿，录制时自动滚动。文稿不进入成片。"
            };
            var microphone = new CheckBox { Content = "同时录制麦克风或采集卡音频", IsChecked = request.Audio };
            microphone.Click += (_, _) => channels.Visibility = microphone.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            var mirror = new CheckBox { Content = "镜像", IsChecked=!deviceMode && request.Mirror && ClipRenderer.Available,IsEnabled = ClipRenderer.Available };
            var beauty = new CheckBox { Content = "轻柔肤", IsChecked=!deviceMode && request.Beauty && ClipRenderer.Available,IsEnabled = ClipRenderer.Available };
            var options = Rail(12); options.Children.Add(mirror); options.Children.Add(beauty);
            var cameraOptions = deviceMode ? Visibility.Collapsed : Visibility.Visible;
            var usePrompt=new CheckBox{Content="使用提词器",IsChecked=store.Draft.CameraEnabled};
            var speed=SelectBox("滚动速度",PrompterDraft.Rates.Select(x=>$"{x:0.##}×").ToArray(),
                PrompterDraft.Rates.ToList().IndexOf(store.Draft.Speed));
            var lines=SelectBox("显示行数",["1 行","2 行","3 行"],store.Draft.Lines-1);
            var fonts=Enumerable.Range(16,25).ToArray();
            var font=SelectBox("字号",fonts.Select(x=>x.ToString()).ToArray(),store.Draft.Font-16);
            var choices=Matrix([-1,8,-1,8,-1]);
            Put(choices,speed);Put(choices,lines,2);Put(choices,font,4);
            options.Visibility=usePrompt.Visibility=cameraOptions;
            bool modelReady=!deviceMode && SpeechReader.Available;
            var follow=new CheckBox{IsChecked=false};
            void ShowScript()
            {
                bool allowed=!deviceMode && usePrompt.IsChecked==true;
                script.Visibility=choices.Visibility=follow.Visibility=allowed?Visibility.Visible:Visibility.Collapsed;
                follow.IsEnabled=allowed && modelReady && microphone.IsChecked==true;
                if(!follow.IsEnabled)follow.IsChecked=false;
                follow.Content=!modelReady?"语音跟行 · 需先在字幕中准备本机模型":
                    microphone.IsChecked!=true?"语音跟行 · 需勾选录制麦克风":"语音跟行 · 本机识别所选录音输入（试验）";
            }
            microphone.Click+=(_,_)=>ShowScript();
            follow.Click+=(_,_)=>speed.IsEnabled=follow.IsChecked!=true;
            follow.Unchecked+=(_,_)=>speed.IsEnabled=true;
            usePrompt.Click+=(_,_)=>ShowScript();
            ShowScript();
            panel.Children.Add(usePrompt); panel.Children.Add(script); panel.Children.Add(choices);
            panel.Children.Add(microphone); panel.Children.Add(channels); panel.Children.Add(follow); panel.Children.Add(options);
            var tip = Copy(deviceMode ? "选择 Windows 识别的视频输入。手机或平板可以经采集卡接入，也可切到窗口模式录制投屏窗口。" :
                ClipRenderer.Available ? "提词不会录入。镜像和柔肤在停止后处理，保留原片。" : "提词不会录入。镜像与柔肤需要本机 FFmpeg。", 12, Sub);
            tip.TextWrapping = TextWrapping.Wrap;
            panel.Children.Add(tip);
            var prompt = new ContentDialog
            {
                XamlRoot = _root.XamlRoot,
                Title = deviceMode ? "录制外接设备" : "录制口播",
                Content = new ScrollViewer { Content = panel, MaxHeight = Math.Min(490, Math.Max(280, _root.ActualHeight - 205)) },
                PrimaryButtonText = deviceMode ? "开始采集" : "开启摄像头并录制",
                CloseButtonText = "取消"
            };
            var action = await prompt.ShowAsync();
            if(!deviceMode)
            {
                store.Change(store.Draft with {Text=script.Text,CameraEnabled=usePrompt.IsChecked==true,
                    Font=fonts[Math.Max(0,font.SelectedIndex)],Speed=PrompterDraft.Rates[Math.Max(0,speed.SelectedIndex)],
                    Lines=Math.Max(1,lines.SelectedIndex+1)});
                store.Flush();
            }
            if (action != ContentDialogResult.Primary) return;

            // The source selectors are immutable throughout a retake. Resolve the
            // default microphone once so a device switch cannot silently change it.
            string folder=RecorderSettings.Load().Folder;
            string video=cameras[choose.SelectedIndex].Id;
            bool audioEnabled=microphone.IsChecked==true;
            string? input=!audioEnabled?null:channels.SelectedIndex>0?inputs[channels.SelectedIndex-1].Id:
                Windows.Media.Devices.MediaDevice.GetDefaultAudioCaptureId(Windows.Media.Devices.AudioDeviceRole.Default);
            if(audioEnabled && string.IsNullOrWhiteSpace(input)){Notify("没有找到录音输入，请重新选择。");return;}
            while(!_closed)
            {
                var take=await RecordStudioTake(folder,video,input,resolution.SelectedIndex==1,deviceMode,
                    mirror.IsChecked==true,follow.IsChecked==true,store);
                if(take.Path==null)return;
                if(take.Action!=TakeEnd.Save)
                {
                    try {await Task.Run(()=>TakeArchive.ArchiveCamera(take.Path));}
                    catch(Exception){Notify("无法移入 BaiCut 回收站，原片保留在保存目录。");return;}
                    if(take.Action==TakeEnd.Discard){Notify("本次录制已移入 BaiCut 回收站。");return;}
                    if(_closed)return;
                    var current=await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture);
                    if(!current.Any(x=>x.Id==video) || input!=null &&
                        !(await DeviceInformation.FindAllAsync(DeviceClass.AudioCapture)).Any(x=>x.Id==input))
                    {Notify("设备已断开，未重录。上一条已放入 BaiCut 回收站。");return;}
                    continue;
                }
                result=take.Path;
                if(!string.IsNullOrEmpty(request.Title))
                {
                    try {result=await Task.Run(()=>TakeArchive.NameCamera(take.Path,request.Title));}
                    catch(Exception){Notify("自定义名称不可用，已保留录制原名。");}
                }
                if(!_closed && (mirror.IsChecked==true || beauty.IsChecked==true))
                    result=await FinishPortrait(result,mirror.IsChecked==true,beauty.IsChecked==true);
                break;
            }
        }
        catch (OperationCanceledException) { Notify("已取消摄像头录制。"); }
        catch (Exception ex) { Notify("摄像头录制未完成，请检查设备和权限。" + ex.Message); }
        finally { _dialog = false; _talking = null; }
        if (result != null && !_closed) await ImportMany([result]);
    }

    private async Task<(string? Path,TakeEnd Action)> RecordStudioTake(string folder,string video,string? input,
        bool fullHd,bool deviceMode,bool mirror,bool follow,PrompterStore store)
    {
        var view = Rail(10, true);
        view.Width = 404;
        var label = Copy("正在开启摄像头…", 13, 0xB5353C, 600);
        var top = Matrix([-1],[30,224]);
        Put(top,label);
        var preview=Put(top,new MediaPlayerElement { AreTransportControlsEnabled=false,Width=396,Height=222,IsHitTestVisible=false },0,1);
        if(mirror)
        {
            preview.RenderTransformOrigin=new Windows.Foundation.Point(.5,.5);
            preview.RenderTransform=new Microsoft.UI.Xaml.Media.ScaleTransform{ScaleX=-1};
        }
        view.Children.Add(top);
        CameraPrompt? read=null;
        if((deviceMode?store.Draft.Open:store.Draft.CameraEnabled) && !string.IsNullOrWhiteSpace(store.Draft.Text))
            read=new CameraPrompt(top,view,store,!deviceMode && follow && input!=null);
        var dialog=new ContentDialog
        {
            XamlRoot=_root.XamlRoot,Title=deviceMode?"外接设备":"摄像头口播",CloseButtonText="停止并保存",
            Content=new ScrollViewer{Content=view,MaxHeight=Math.Max(220,_root.ActualHeight-208),
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}
        };
        TakeEnd outcome=TakeEnd.Save;
        var actions=StudioTakeActions(view,dialog,next=>outcome=next);
        _talking = dialog;
        var visible = dialog.ShowAsync();
        using var devicePreview = new MediaPlayer { AutoPlay = false, IsMuted = true };
        using var timer = new TimerScope(DispatcherQueue.CreateTimer());
        await using var camera = new DeviceTake();
        Windows.Media.Core.MediaSource? liveSource = null;
        bool stopped = false;
        dialog.Closing += (_, _) => {stopped=true;read?.Stop();};
        try
        {
            await camera.Start(folder,true,input!=null,()=>stopped,video,input,fullHd);
            var elapsed = Stopwatch.StartNew();
            if (!stopped)
            {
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
                    label.Text = (deviceMode ? "● 设备   " : input!=null ? "● 摄像头与麦克风  " : "● 摄像头  ") + Stamp(EditSession.Ticks(elapsed.Elapsed));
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
            if(camera.Failure!=null)
            {
                Notify("摄像头录制中断，请核对已保存的内容。");
                return (path,TakeEnd.Save);
            }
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
            var warning=Copy(restart?"当前片段会移入 BaiCut 回收站，再用原设备重新录制。":"当前片段会移入保存目录下的 BaiCut 回收站。",12,Sub);
            warning.TextWrapping=TextWrapping.Wrap;
            confirm.Children.Add(warning);
            Pair(confirm,"取消",restart?"确认重录":"移到回收站",()=>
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
        Put(bar,Word("重新录制…","使用原设备重新录制",()=>Ask(TakeEnd.Restart),0,"\uE72C",fill:Paper)).IsEnabled=false;
        Put(bar,Word("丢弃这次录制…","将当前片段移入回收站",()=>Ask(TakeEnd.Discard),0,"\uE74D",fill:Paper),2).IsEnabled=false;
        bar.IsHitTestVisible=false;bar.Opacity=.45;
        view.Children.Add(bar);
        view.Children.Add(confirm);
        return bar;
    }

    private async Task<string> FinishPortrait(string original, bool mirror, bool beauty)
    {
        using var stop = new CancellationTokenSource();
        _exportCancel = stop;
        var meter = new ProgressBar { Width = 320, Minimum = 0, Maximum = 100, Foreground = ColorOf(Blue) };
        var dialog = new ContentDialog { XamlRoot = _root.XamlRoot, Title = "处理口播镜头", Content = meter, CloseButtonText = "使用原片" };
        bool done = false;
        dialog.Closing += (_, _) => { if (!done) stop.Cancel(); };
        try
        {
            var shown = dialog.ShowAsync();
            try
            {
                var raw = await VideoAsset.Load(original);
                var clip = new EditClip(Guid.NewGuid(), raw.Id, 0, raw.Duration);
                return await ClipRenderer.Render(raw, clip, new(beauty ? ClipEffect.Beauty : ClipEffect.Mirror, Flip: mirror),
                    Path.GetDirectoryName(original)!, new Progress<double>(v => meter.Value = v), stop.Token);
            }
            finally { done = true; dialog.Hide(); await shown; }
        }
        catch (OperationCanceledException) { return original; }
        catch (Exception ex) { Notify("口播已录制，效果处理失败，已保留原片。" + ex.Message); return original; }
        finally { _exportCancel = null; }
    }

    private sealed class TimerScope(Microsoft.UI.Dispatching.DispatcherQueueTimer timer) : IDisposable
    {
        public Microsoft.UI.Dispatching.DispatcherQueueTimer Clock => timer;
        public void Dispose() => Clock.Stop();
    }
}

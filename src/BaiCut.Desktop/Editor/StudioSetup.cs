using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Devices.Enumeration;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private sealed record StudioPlan(StudioRequest Settings,PrompterStore Store,
        PrompterScript.Position? Start,bool Follow,bool AllowFollow);

    private async Task<StudioPlan?> PrepareStudio(bool deviceMode,StudioRequest request,
        PrompterScript.Position? prior,bool allowFollow)
    {
        Program.Trace($"Prepare studio loaded={_root.IsLoaded} root={_root.XamlRoot!=null}");
        var panel = Rail(10, true);
        panel.Width = 404;
        // Device enumeration starts only after the user explicitly opens this sheet.
        static async Task<(string Id,string Name)[]> Sources(DeviceClass kind)
        {
#if BAICUT_DIAGNOSTICS
            if (Program.Inspect!=null && !Program.LiveStudioPreview)
                return [(kind.ToString(), "模拟输入")];
#endif
            var devices=await DeviceInformation.FindAllAsync(kind);
            return devices.Select(x=>(x.Id,x.Name)).ToArray();
        }
        bool preferRate=!deviceMode&&RecorderSettings.Load().PreferCameraRate;
        var cameras = await Sources(DeviceClass.VideoCapture);
        if (_closed || _leavingStudio) return null;
        if (cameras.Length == 0) { Notify(deviceMode ? Ui("未找到视频采集卡或摄像头。也可以选择投屏软件的窗口。") : Ui("未检测到摄像头。")); return null; }
        var inputs = await Sources(DeviceClass.AudioCapture);
        if (_closed || _leavingStudio) return null;
        _studioNotice=null;
        int cameraIndex=Array.FindIndex(cameras,x=>x.Id==request.Camera);
        int audioIndex=Array.FindIndex(inputs,x=>x.Id==request.Input);
        if(((request.Phone || request.Camera!=null) && cameraIndex<0) || (request.Audio && request.Input!=null && audioIndex<0))
        {
            Notify(Ui("已选设备不在线，请重新检测或在录制条选择其他设备。"));
            return null;
        }
        var choose = SelectBox(deviceMode ? Ui("视频输入 · 摄像头或 UVC 采集卡") : Ui("摄像头"), cameras.Select(x => x.Name).ToArray(),Math.Max(0,cameraIndex));
        if(request.Phone) choose.IsEnabled=false;
        var resolution = SelectBox(Ui("录制清晰度"), ["720p", "1080p"],request.FullHd?1:0);
        var channels = SelectBox(Ui("音频输入"), [request.Phone?Ui("请选择采集卡的声音输入"):Ui("默认麦克风"), .. inputs.Select(x => x.Name)],audioIndex+1);
        bool professional=ProductionCapture.Available;
        if(!professional&&request.Codec==CaptureCodec.ProRes422){Notify(Ui("请安装完整的 ProRes 组件。"));return null;}
        var format=SelectBox(Ui("编码格式"),professional?["H.264","HEVC","ProRes 422 · MOV"]:["H.264","HEVC"],
            Enum.IsDefined(request.Codec)?(int)request.Codec:0);
        var store=new PrompterStore(DispatcherQueue);
        store.SaveFailed+=()=>{if(!_closed)Notify(Ui("提词器文稿未保存，请检查数据目录。"));};
        var cameraPreview=new InputPreview();
        var levelPreview=new InputPreview();
        var show=new CheckBox{Content=Ui("开启预览"),IsChecked=false};
        var usePrompt=new CheckBox{Content=Ui("提词器"),IsChecked=!deviceMode && store.Draft.StudioOpen,
            Visibility=deviceMode?Visibility.Collapsed:Visibility.Visible};
        var microphone=new CheckBox{Content=deviceMode?Ui("录制设备声音"):Ui("麦克风"),IsChecked=request.Audio};
        var mirror=new CheckBox{Content=Ui("镜像"),IsChecked=!deviceMode && request.Mirror,
            Visibility=deviceMode?Visibility.Collapsed:Visibility.Visible};
        var beauty=new CheckBox{Content=Ui("轻柔肤"),IsChecked=!deviceMode && request.Beauty && ClipRenderer.Available,
            IsEnabled=ClipRenderer.Available,Visibility=deviceMode?Visibility.Collapsed:Visibility.Visible};
        bool modelReady=!deviceMode && SpeechReader.Available;
        var follow=new CheckBox{Content=modelReady?Ui("本机语音跟行"):Ui("语音跟行 · 需先准备本机字幕模型"),IsChecked=modelReady && allowFollow};
        var sourceRow=Matrix([-1,8,106]);
        Put(sourceRow,choose);Put(sourceRow,show,2).VerticalAlignment=VerticalAlignment.Bottom;
        panel.Children.Add(sourceRow);

        var stage=Matrix([-1],[0,222]);
        var feed=Put(stage,new Grid{CornerRadius=new(10),Background=ColorOf(0x17191D)},0,1);
        panel.Children.Add(stage);
        CameraPrompt? cues=deviceMode?null:new CameraPrompt(stage,panel,store,false,true,usePrompt.IsChecked==true,start:prior);
        var toggles=Rail(8);
        toggles.Children.Add(usePrompt);toggles.Children.Add(mirror);toggles.Children.Add(beauty);
        if(!deviceMode)panel.Children.Add(toggles);
        var soundRow=Matrix([deviceMode?164:112,6,-1]);
        Put(soundRow,microphone);Put(soundRow,follow,2);
        panel.Children.Add(soundRow);
        panel.Children.Add(channels);
        var wave=new Grid{Height=40};
        panel.Children.Add(wave);
        var quality=Matrix([-1,10,-1]);
        Put(quality,resolution);Put(quality,format,2);
        panel.Children.Add(quality);
        var proInfo=Tip(Ui("ProRes 422 · 最高 30 帧，文件较大。建议使用 SSD。"));
        void UpdateCodec()
        {
            proInfo.Visibility=format.SelectedIndex==2?Visibility.Visible:Visibility.Collapsed;
            beauty.IsEnabled=format.SelectedIndex!=2&&ClipRenderer.Available;
            if(!beauty.IsEnabled)beauty.IsChecked=false;
        }
        panel.Children.Add(proInfo);format.SelectionChanged+=(_,_)=>UpdateCodec();UpdateCodec();
        var tip=Copy(request.Phone?Ui("预览不保存。录制设备声音时，请选与这台手机或采集卡对应的音频输入。"):deviceMode?Ui("预览不保存，选择设备后再开始采集。"):
            Ui("讲稿仅保存在本机，不进入画面。开启麦克风可看电平。勾选语音跟行后，试读和录制时均在本机识别。"),12,Sub);
        tip.TextWrapping=TextWrapping.Wrap;panel.Children.Add(tip);

        string? Input()=>microphone.IsChecked!=true?null:channels.SelectedIndex>0?inputs[channels.SelectedIndex-1].Id:
            request.Phone?null:Windows.Media.Devices.MediaDevice.GetDefaultAudioCaptureId(Windows.Media.Devices.AudioDeviceRole.Default);
        bool active=false,listen=false;
        string? monitoredInput=null;
        void Refresh()
        {
            if(!active || _closed)return;
            bool enabled=usePrompt.IsChecked==true;
            feed.Children.Clear();
            if(show.IsChecked==true && choose.SelectedIndex>=0)
                feed.Children.Add(cameraPreview.Show(true,cameras[choose.SelectedIndex].Id,396,mirror.IsChecked==true,preferRate:preferRate));
            else
            {
                _=cameraPreview.Stop();
                var placeholder=Copy(Ui("开启预览，检查取景"),13,0xADB5C4,510);
                placeholder.HorizontalAlignment=HorizontalAlignment.Center;
                if(enabled){placeholder.VerticalAlignment=VerticalAlignment.Bottom;placeholder.Margin=new(0,0,0,14);}
                feed.Children.Add(placeholder);
            }
            if(cues!=null && cues.Showing!=enabled)cues.SetVisible(enabled);
            var mic=microphone.IsChecked==true;
            channels.Visibility=wave.Visibility=mic?Visibility.Visible:Visibility.Collapsed;
            follow.Visibility=enabled?Visibility.Visible:Visibility.Collapsed;
            follow.IsEnabled=mic && enabled && modelReady;
            bool next=follow.IsEnabled && follow.IsChecked==true;
            string? endpoint=null;
            if(mic)
            {
                try {endpoint=Input();}catch(Exception){ }
            }
            if(next!=listen || monitoredInput!=endpoint)cues?.SetVoice(false);
            monitoredInput=string.IsNullOrEmpty(endpoint)?null:endpoint;
            listen=next && monitoredInput!=null;
            cues?.SetVoice(listen);
            wave.Children.Clear();
            if(monitoredInput==null)
            {
                _=levelPreview.Stop();
                if(mic)wave.Children.Add(Copy(request.Phone?Ui("请选择对应的设备声音，或关闭录音。"):Ui("无法连接麦克风，请选择其他设备。"),12,Sub));
            }
            else wave.Children.Add(levelPreview.Show(false,monitoredInput,384,follow:listen?cues!.Rehearse:null));
        }
        show.Click+=(_,_)=>Refresh();
        choose.SelectionChanged+=(_,_)=>Refresh();
        channels.SelectionChanged+=(_,_)=>Refresh();
        mirror.Click+=(_,_)=>Refresh();
        microphone.Click+=(_,_)=>Refresh();
        follow.Click+=(_,_)=>Refresh();
        usePrompt.Click+=(_,_)=>Refresh();
        string actionName=deviceMode?Ui("开始采集"):Ui("开始录制");
        ContentDialogResult action;
        void ReadyForPreview()
        {
#if BAICUT_DIAGNOSTICS
            if (Program.Inspect!=null)
            {
                usePrompt.IsChecked=false;
                follow.IsChecked=false;
                if(!Program.LiveStudioPreview)channels.SelectedIndex=1;
                microphone.IsChecked=true;
                show.IsChecked=true;
            }
#endif
            active=true;
            Refresh();
#if BAICUT_DIAGNOSTICS
            if (Program.Inspect!=null) _=InspectSetup();
#endif
        }
#if BAICUT_DIAGNOSTICS
        async Task InspectSetup()
        {
            try
            {
                if (Program.LiveStudioPreview) await Task.Delay(2900);
                else
                {
                    await Task.Delay(180);
                    if(_root.Children.Count!=1 || !cameraPreview.IsAttached || !levelPreview.IsAttached)
                        throw new InvalidOperationException("Camera page controls not attached.");
                    Program.Trace("Simulated camera and waveform mounted without acquiring devices.");
                }
            }
            catch (Exception ex) { Program.Failure(ex); }
            finally { _studioChoice?.TrySetResult(ContentDialogResult.None); }
        }
#endif
        try
        {
            if(_studioOnly)
                action=await StudioPage(panel, actionName, ReadyForPreview);
            else
            {
                var prompt=new ContentDialog
                {
                    XamlRoot=_root.XamlRoot,Title=deviceMode?Ui("录制外接设备"):Ui("摄像头口播"),
                    Content=new ScrollViewer{Content=panel,MaxHeight=Math.Min(656,Math.Max(285,_root.ActualHeight-210))},
                    PrimaryButtonText=actionName,CloseButtonText=Ui("取消")
                };
                prompt.Opened+=(_,_)=>ReadyForPreview();
                prompt.Closing+=(_,_)=>{active=false;_=cameraPreview.Stop();_=levelPreview.Stop();};
                _talking=prompt;
                action=await prompt.ShowAsync();
            }
        }
        finally
        {
            active=false;
            _talking=null;
            cues?.Commit();
            cues?.Stop();
            await Task.WhenAll(cameraPreview.Stop(),levelPreview.Stop()).WaitAsync(TimeSpan.FromSeconds(6));
#if BAICUT_DIAGNOSTICS
            if (Program.LiveStudioPreview)
            {
                int frames=cameraPreview.Callbacks, levels=levelPreview.Callbacks;
                await Task.Delay(125);
                Program.Trace($"Live preview frames={frames}, meterCallbacks={levels}, released={cameraPreview.Callbacks==frames && levelPreview.Callbacks==levels}.");
            }
#endif
        }
        if(Program.Inspect!=null || _leavingStudio)return null;
        if(!deviceMode)
        {
            store.Change(store.Draft with {CameraEnabled=usePrompt.IsChecked==true});
            store.Flush();
        }
        if(action!=ContentDialogResult.Primary || _closed)return null;
        var anchor=cues?.Bookmark;
        var selectedCodec=(CaptureCodec)Math.Clamp(format.SelectedIndex,0,professional?2:1);

        // The source selectors are immutable throughout a retake. Resolve the
        // default microphone once so a device switch cannot silently change it.
        string video=cameras[choose.SelectedIndex].Id;
        bool audioEnabled=microphone.IsChecked==true;
        string? input=monitoredInput;
        if(audioEnabled && string.IsNullOrWhiteSpace(input)){Notify(Ui("没有找到录音输入，请重新选择。"));return null;}
        return new(request with {Camera=video,Input=input,Audio=audioEnabled,FullHd=resolution.SelectedIndex==1,
            Codec=selectedCodec,Mirror=mirror.IsChecked==true,Beauty=beauty.IsChecked==true},
            store,anchor,listen,follow.IsChecked==true);
    }
}

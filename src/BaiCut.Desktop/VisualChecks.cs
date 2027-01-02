#if BAICUT_DIAGNOSTICS
using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;

namespace BaiCut.Desktop;

internal sealed partial class RecorderWindow
{
    private async Task InspectAsync(string folder)
    {
        try
        {
            bool layout=File.Exists(Path.Combine(folder,"interface.bench"));
            var layoutErrors=new HashSet<string>();
            void VerifyLayout(string page)
            {
                if(_card==null)return;
                var nodes=Inspection.Descendants(_card).ToArray();
                double Y(FrameworkElement item)=>item.TransformToVisual(_card).TransformPoint(new(0,item.ActualHeight/2)).Y;
                double X(FrameworkElement item)=>item.TransformToVisual(_card).TransformPoint(new(0,0)).X;
                var keys=nodes.OfType<Button>().ToArray();
                if(page is "camera-input" or "files" or "settings-en" or "settings" or "camera-en" or "files-en" or "live-menu")
                    foreach(var t in nodes.OfType<TextBlock>().Where(t=>t.IsTextTrimmed))
                        layoutErrors.Add(page+" clipped label: "+t.Text);
                Button KeyNamed(string label)=>keys.First(k=>AutomationProperties.GetName(k).StartsWith(label+" ",StringComparison.Ordinal));
                void Aligned(params string[] labels)
                {
                    var xs=labels.Select(t=>X(KeyNamed(t))).ToArray();
                    if(xs.Max()-xs.Min()>.7)layoutErrors.Add(page+" controls: "+string.Join("/",xs));
                }
                if(page=="files")Aligned("分辨率","编码格式","录制显卡");
                if(page=="camera-input")
                {
                    foreach(var (caption,hint) in new[]{("镜像","摄像头镜像"),("录制时悬浮预览","录制时悬浮预览")})
                    {
                        var text=nodes.OfType<TextBlock>().First(t=>t.Text==caption);
                        if(Math.Abs(Y(text)-Y(KeyNamed(hint)))>1)layoutErrors.Add(page+" "+caption+" off center");
                    }
                    Aligned("外观","AI 背景","低光","采集分辨率");
                }
                if(page=="live-menu")
                {
                    var captions=nodes.OfType<TextBlock>().Where(t=>t.Text is "添加录制标记" or "录制画面中隐藏桌面文件" or "丢弃这次录制…").ToArray();
                    if(captions.Length!=3||captions.Max(X)-captions.Min(X)>.6)layoutErrors.Add("Live menu label column");
                }
            }

            async Task Save(string name)
            {
                Render(false);
                await Task.Delay(185);
                await Inspection.SaveAsync(_root, folder, name);
                if(layout)VerifyLayout(name);
            }

            if(Program.MotionCheck){await CheckBarMotion(folder);return;}
            if(Program.LivePortraitPreview || File.Exists(Path.Combine(folder,"matte.bench")))
            {
                await InspectPortraitCamera(folder,Program.LivePortraitPreview);
                return;
            }
            if(File.Exists(Path.Combine(folder,"approval.bench")))
            {
                _settings.Screen=false;_settings.SystemAudio=true;_settings.OnlyAppAudio=true;
                _settings.TypingHints=true;_settings.KeyboardHints=false;
                var display=new SourceChoice(0,0,true,"Test Display","1920 × 1080");
                var window=new SourceChoice(0,0,false,"Test Window","1920 × 1080");
                if(!AgentCaptureSettings(display).Contains("系统声关")||
                   !AgentCaptureSettings(window).Contains("仅录所选窗口的应用")||
                   !AgentCaptureSettings(window).Contains("打字节奏开"))
                    throw new InvalidOperationException("MCP consent must match the actual source, sound scope and typing setting.");
                _settings.Screen=true;
                if(!AgentCaptureSettings(window).Contains("系统声关"))
                    throw new InvalidOperationException("A disabled input must remain off.");
                Program.Trace("Recorder consent OK");
                return;
            }
            if(File.Exists(Path.Combine(folder,"support.bench")))
            {
                await UpdateWindow.InspectAsync(this,folder);
                return;
            }
            if(File.Exists(Path.Combine(folder,"bubble.bench")))
            {
                _camera=true;
                _devices=[("fake","模拟输入")];_input=InputSource.Camera;_sheet=Sheet.Input;
                await Save("bubble-settings");
                _sheet=Sheet.None;
                Render(false);
                var input=await Windows.Storage.StorageFile.GetFileFromPathAsync(Path.Combine(folder,"BaiCut.mp4"));
                for(int round=0;round<2;round++)
                {
                    var camera=_bubble=new LiveCameraWindow(this);
                    try
                    {
                        camera.Present(Windows.Media.Core.MediaSource.CreateFromStorageFile(input),true);
                        await Task.Delay(520);
                        if(!camera.Protected || camera!=_bubble)throw new InvalidOperationException("Preview exclusion failed.");
                        for(int shape=0;shape<3;shape++)
                        {
                            _settings.CameraShape=shape;
                            camera.LayoutBubble();
                            if(camera.AppWindow.Size.Width<=0 || !camera.AppWindow.IsVisible)
                                throw new InvalidOperationException("Hidden bubble.");
                        }
                    }
                    finally{EndBubble();}
                }
                _camera=false;
                Program.Trace("Floating preview attached, excluded, reshaped and released twice.");
            }
            if(File.Exists(Path.Combine(folder,"prompt.zh.pcm")) && !File.Exists(Path.Combine(folder,"full.bench")))
            {
                _sheet=Sheet.Settings;
                await Save("settings");
                TogglePrompt();
                if(_prompt==null)throw new InvalidOperationException("Missing floating script.");
                await _prompt.Check(folder);
                _flow.Begin();
                await Save("targets");
                if(_prompt.IsShowing)throw new InvalidOperationException("Did not suspend while picking.");
                _flow.Arm();_flow.Start();_flow.Live();_screenCapture=true;
                await Save("live");
                if(!_prompt.IsShowing)throw new InvalidOperationException("Protected script did not resume.");
                TogglePrompt();
                _screenCapture=false;
                _flow.Stop();_flow.Complete();
                Reset();
                Program.Trace("Completed prompt checks");
                return;
            }

            // Test the same scheduled worker using private generated points, never real input.
            int generated=0;
            await using(var probe=new PointerSampler(()=>
            {
                var n=++generated;
                return new PointerSample(n*720L,.15+n%10*.05,.5,true,n==4,CursorShape.Hand);
            }))
            {
                await Task.Delay(350);
                probe.Stop();
                var sample=await probe.Result;
                if(sample.Samples.Count<5 || sample.Clicks.Count!=1 || sample.Samples[^1].Shape!=CursorShape.Hand)
                    throw new InvalidOperationException("Synthetic pointer worker did not deliver a full drag.");
                Program.Trace($"Pointer sampler {sample.Samples.Count} synthetic observations");
            }
            Program.Trace($"Display affinity = {_canExclude}, DPI = {_scale}");
            PrepareFirstUse();
            await FirstLaunchIntroduction.InspectAsync(this, _brandAnchor!, folder);
            await UpdateWindow.InspectAsync(this, folder);
            await Save("privacy");
            StepGuide(true);
            StepGuide(true);
            StepGuide(true);
            if (_tour?.Target != "recorder.source" || !GuideJournal.Seen(GuideKind.Permissions))
                throw new InvalidOperationException("First-use handoff failed.");
            await Save("guide");
            StepGuide(true);
            StepGuide(false);
            if (_tour?.Index != 0) throw new InvalidOperationException("Cannot go back.");
            Dismiss();
            PrepareFirstUse();
            if (_tour != null || GuideJournal.Seen(GuideKind.Editor)) throw new InvalidOperationException("Skip or state isolation failed.");
            OpenRecorderHelp();
            await Save("help");
            ReplayGuide(GuideKind.Recorder);
            StepGuide(true);
            StepGuide(true);
            StepGuide(true);
            if (_sheet != Sheet.None || _tour != null) throw new InvalidOperationException("Replay did not finish.");
            await Save("window");
            _microphone=true;
            OpenInput(InputSource.Microphone);
            await Save("microphone-input");
            _microphone=false;_camera=true;
            OpenInput(InputSource.Camera);
            await Save("camera-input");
            if(layout){SwitchLanguage();await Save("camera-en");SwitchLanguage();}
            await _preview.CheckStream(folder);
            _camera=false;
            _settings.Codec=CaptureCodec.Hevc;_settings.CompactWindow=true;
            _sheet=Sheet.Files;
            await Save("hevc");
            _settings.Codec=CaptureCodec.H264;_settings.CompactWindow=false;
            _settings.SystemAudio=true;
            _settings.OnlyAppAudio=true;
            OpenInput(InputSource.System);
            await Save("audio-input");
            Dismiss();
            SwitchMode(-1);
            if(!_phone || _phoneAudio || _microphone || SystemOn)throw new InvalidOperationException("Phone mode inherited desktop inputs.");
            Pick();
            await Save("phone-sources");
            ShowUsb();
            if(!_usbPage || _phoneAudio || _usbTool==null)throw new InvalidOperationException("Android USB sheet");
            await Save("android");
            _usbChoices=PhoneInput.UsbDevices("A device model:Android_Demo\nB unauthorized");
            Render(false);
            await Save("android-choice");
            if(_choices.Count!=2 || Phase!=RecorderPhase.Picking)throw new InvalidOperationException("Missing mirror fixtures");
            ShowApple();
            if(!_applePage||_phoneAudio||_usbPage||_mirror!=null)throw new InvalidOperationException("Apple input is opt-in");
            await Save("apple");
            ScanPhone(true);
            if(_receivers.Length!=1)throw new InvalidOperationException("Missing device fixture");
            await Save("phone-devices");
            Dismiss();
            SwitchMode(-1);SwitchMode(-1);
            await Save("studio");
            _sheet=Sheet.Settings;
            await Save("studio-settings");
            _sheet=Sheet.None;
            SwitchMode(1);SwitchMode(1);SwitchMode(1);
            var start = AppWindow.Position;
            _drag.Begin(42, 700, 116, start.X, start.Y);
            MoveHeldPanel(42, new Windows.Graphics.PointInt32(773, 155));
            var moved = AppWindow.Position;
            EndDrag(42);
            MoveHeldPanel(42, new Windows.Graphics.PointInt32(910, 200));
            if (moved.X != start.X + 73 || moved.Y != start.Y + 39 ||
                AppWindow.Position.X != moved.X || AppWindow.Position.Y != moved.Y)
                throw new InvalidOperationException("Press-relative window movement or release failed.");
            Program.Trace("Native move +73,+39 and release verified");
            _settings.SystemAudio = true;
            SwitchMode(1);
            if(SystemOn)throw new InvalidOperationException("Window audio scope expanded to the desktop.");
            _settings.OnlyAppAudio=false;
            await Save("screen");
            SwitchMode(1);
            if (!_settings.Region || !_settings.Screen) throw new InvalidOperationException("Region switch failed.");
            await Save("region");
            SwitchMode(-1);
            _sheet = Sheet.Settings;
            _settings.HideDesktopFiles=true;
            await Save("settings");
            SwitchLanguage();
            if(!UiText.English||Ui("录制设置")!="Settings"||_sheet!=Sheet.Settings)
                throw new InvalidOperationException("English recorder labels");
            await Save("settings-en");
            SwitchLanguage();
            _sheet=Sheet.Files;
            await Save("files");
            if(layout){SwitchLanguage();await Save("files-en");SwitchLanguage();}
            TogglePrompt();
            if(_prompt==null)throw new InvalidOperationException("No script window.");
            await _prompt.Check(folder);
            _sheet=Sheet.Pointer;
            await Save("pointer");
            _sheet = Sheet.None;
            _settings.Screen = false;
            _choices = [new(0, 0, false, "BaiCut · 录制测试", "1920 × 1080"), new(0, 0, false, "项目说明", "1280 × 720")];
            Pick();
            await Save("targets");
            if(_prompt.IsShowing)throw new InvalidOperationException("Script not suspended during target selection.");
            Dismiss();
            _flow.Begin();
            _flow.Arm();
            _seconds = _settings.Countdown = 3;
            _countdown.Restart();
            await Save("countdown");
            _flow.Start();
            _flow.Live();
            await Save("live");
            if(!_prompt.IsShowing)throw new InvalidOperationException("Script not restored during recording.");
            TogglePrompt();
            if(_prompt.IsShowing || _script.Draft.Open)throw new InvalidOperationException("Script not closed.");
            _screenCapture=true;
            _sheet=Sheet.Details;
            await Save("live-menu");
            AskToFinish(TakeEnd.Restart);
            await Save("restart");
            Dismiss();
            _flow.TogglePause();
            await Save("paused");
            _settings.Dark=true;
            AskToFinish(TakeEnd.Discard);
            await Save("discard");
            Dismiss();
            _screenCapture=false;
            _settings.Dark=false;
            _flow.TogglePause();
            _settings.KeyboardHints=true;
            _qualityWarning=true;
            _microphone=true;
            _health.Observe(0,0,0,false);
            _health.Observe(1000,54,6,false);
            await Save("recording-warning");
            _settings.KeyboardHints=_qualityWarning=_microphone=false;
            _compact = true;
            await Save("mini");
            _flow.Stop();
            _compact = false;
            _flow.Complete();
            _last = new RecordedClip(Path.Combine(folder, "BaiCut.mp4"), TimeSpan.FromSeconds(6),
                new CaptureSize(1920, 1080), false, 358, 358, 0, 0, 0, null, "模拟输入  ·  BaiCut")
                {MaxSourceGapMs=41.73, MaxArrivalGapMs=41.84,MaxWriteMs=3.42,MaxConvertMs=1.27,MaxBuffered=1};
            _archived=BoardMedia.Take(_last,DateTimeOffset.Now);
            _metrics=DescribeTake(_last);
            Render(false);
            await Task.Delay(1800);
            await Inspection.SaveAsync(_root, folder, "review");
            _sheet=Sheet.Archive;
            await Save("destination");
            _sheet=Sheet.None;
            ShowReport();
            await Save("capture-report");
            Reset();
            _sheet=Sheet.Settings;
            await Save("report-link");
            Dismiss();_metrics=null;
            _settings.Dark = true;
            await Save("dark");
            ReplayGuide(GuideKind.Recorder);
            StepGuide(true);
            await Save("dark-guide");
            Dismiss();
            _sheet = Sheet.Settings;
            await Save("dark-settings");
            if(layoutErrors.Count>0)throw new InvalidOperationException(string.Join(" | ",layoutErrors));
            Program.Trace("Completed");
        }
        catch (Exception error) { Program.Failure(error); }
        finally { Quit(); }
    }
}
#endif

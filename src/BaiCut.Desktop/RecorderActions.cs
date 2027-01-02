using System.Diagnostics;
using BaiCut.Core;
using BaiCut.Media.Windows;

namespace BaiCut.Desktop;

internal sealed partial class RecorderWindow
{
    private string? _shownWarning;

    private void Pick()
    {
        if (_launchingStudio) return;
        LeaveRecorderGuide();
        if (Phase == RecorderPhase.Picking) { Dismiss(); return; }
        if (_studioMode > 0 && Phase == RecorderPhase.Idle) { OpenEditor(null, _studioMode); return; }
        if (!_flow.Begin()) return;
        _toast = null;
        _sheet = Sheet.Sources;
        if (_phone)ResetPhone();
        ReloadSources();
    }

    private void ReloadSources()
    {
        if (_phone){ ScanPhone(_phoneDevices,initial:true); return; }
        if (Program.Inspect == null)
            _choices = _settings.Screen ? Native.Displays() : Native.ListWindows();
#if BAICUT_DIAGNOSTICS
        else if (Program.FixturePid != 0)
            _choices = Native.ListWindows().Where(IsFixture).ToList();
#endif
        Render();
    }

    private static bool IsFixture(SourceChoice source) =>
        Program.FixturePid != 0 && !source.Display && source.ProcessId == Program.FixturePid &&
        source.Name == "BaiCut Fixture " + Path.GetFileName(Program.Inspect);

    private FrameRect? _crop;
    private SourceChoice? _activeSource;

    private async void Choose(SourceChoice source)
    {
        if (Phase != RecorderPhase.Picking || source.Display != (!_phone && _settings.Screen) ||
            (Program.Inspect != null && !IsFixture(source))) return;
        try
        {
            _crop = null;
            if (!_phone && _settings.Screen && _settings.Region)
            {
                var screen = Native.DisplayBounds(source.Handle);
                _sheet = Sheet.None;
                _shadow.Hide();
                AppWindow.Hide();
                try
                {
                    using var picker = new RegionPicker(screen);
                    _crop = await picker.Select();
                }
                finally { if (!_closing) { AppWindow.Show(); Activate(); } }
                if (_closing) return;
                if (_crop == null) { Dismiss(); return; }
                var after = Native.DisplayBounds(source.Handle);
                if (!after.Equals(screen)) throw new InvalidOperationException(Ui("显示器已变化，请重新框选。"));
            }
            ArmTarget(source,source.Open());
        }
        catch (Exception error) { _flow.Reset(); ShowError(Explain(error)); }
    }

    private TakeSource _armedSource;
    private string _takeTitle="";
    private TakeEnd _finishing;
    private TakeEnd _confirmation;
    private long _confirmationId;
    private CaptureHealth _health=new();

    private static TakeSource Identity(SourceChoice source,FrameRect? crop)
    {
        if(!source.Display)return new(source.Handle.ToInt64(),source.ProcessId,"",default,null);
        var area=Native.DisplayBounds(source.Handle);
        return new(source.Handle.ToInt64(),0,source.Device,new(area.Left,area.Top,area.Width,area.Height),crop);
    }

    private void ArmTarget(SourceChoice source,RecordingTarget selected)
    {
        _armedSource=Identity(source,_crop);
        _selection=selected;
        _activeSource = source;
        if (!_flow.Arm()) return;
        _prompt?.MarkTakeStart();
        _sheet = Sheet.None;
        _sourceName = _crop is { } box ? UiF($"区域 · {box.Width} × {box.Height}") : source.Name;
        _choices = [];
        if (!source.Display && Program.Inspect == null) Native.SetForegroundWindow(source.Handle);
        if (_settings.Countdown == 0) { StartRecording(); return; }
        _seconds = _settings.Countdown;
        _countdown.Restart();
        if (Program.Inspect == null) Native.RegisterHotKey(_hwnd, Native.CancelKey, 0x4000, 0x1B);
        Render();
    }

    private void Retake(SourceChoice previous,RecordingTarget selected,TakeSource identity,bool camera)
    {
        if(_closing || _session!=null || Phase!=RecorderPhase.Idle)return;
        try
        {
            if(!identity.Matches(Identity(previous,_crop)) || Program.Inspect!=null && !IsFixture(previous))
                throw new InvalidOperationException(Ui("录制对象已改变。请重新选择，上一条可在 BaiCut 回收站中找回。"));
            // Validate the HWND/PID or display identity again. Reuse the original
            // GraphicsCaptureItem to avoid following a recycled window handle.
            _=previous.Open();
            if(!_flow.Begin())return;
            _camera=camera;
            _prompt?.RestartReading();
            ArmTarget(previous,selected);
        }
        catch(Exception)
        {
            _flow.Reset();_selection=null;_activeSource=null;_camera=false;
            ShowError(Ui("原窗口或屏幕已不可用，未开始重录。可在「文件与画质」打开 BaiCut 回收站。"));
        }
    }

    private void Tick()
    {
        if (_closing) return;
        if (!_dragging && _toast is not null && Environment.TickCount64 >= _toastUntil)
        {
            _toast = null;
            Render(false);
        }
        if (Phase == RecorderPhase.Countdown)
        {
            int seconds = _settings.Countdown - (int)_countdown.Elapsed.TotalSeconds;
            if (seconds <= 0) { StartRecording(); return; }
            if (_countdownRing != null)
                _countdownRing.Value = _motion ? _settings.Countdown - _countdown.Elapsed.TotalSeconds : seconds;
            if (seconds != _seconds && _clockText != null)
            {
                _seconds = seconds;
                _clockText.Text = seconds.ToString();
                if (_motion) InterfaceMotion.Cue(_clockText, 175, 4);
            }
        }
        if (_viewfinder!=null) RefreshPhoneView();
        if (_session is not { } capture) return;
        EnsureRecordingBar();
        if (capture.IsLive && !capture.Stopping && _flow.Live())
        {
            if (_startedCamera != 0)
                _offset = Math.Max(0, EditSession.Ticks(Stopwatch.GetElapsedTime(_startedCamera) - capture.Elapsed));
            Render(false);
            EnsureRecordingBar(true);
            ShowBubble();
            if (Program.Inspect == null && (_stopHotKey != DefaultStopKey || _pauseHotKey != DefaultPauseKey))
                Toast(UiF($"暂停  {_pauseHotKey ?? Ui("用按钮")}   ·   停止  {_stopHotKey ?? Ui("用按钮")}"));
        }
        if (Phase is RecorderPhase.Live or RecorderPhase.Paused)
        {
            UpdateSignal(capture);
            if (_sheet==Sheet.RecordingInfo)RefreshCaptureInfo();
            string time = DisplayTime();
            if (_clockText != null && _clockText.Text != time) _clockText.Text = time;
            if (capture.Warning is { } warning && _shownWarning != warning)
            {
                _shownWarning = warning;
                Toast(warning);
            }
            if (_cameraTake?.Failure != null && _stoppingCamera == null)
            {
                EndBubble();
                _stoppingCamera = _cameraTake.Stop(true);
                Toast(Ui("摄像头已中断，屏幕仍在录制。"));
            }
            if (capture.Stopping) Stop();
        }
    }

    private async void StartRecording()
    {
        if (_selection == null || !_flow.Start()) return;
        _countdown.Stop();
        _sheet = Sheet.None;
        _toast = _shownWarning = null;
        _markers.Clear();
        _health=new();
        _qualityWarning=false;
        _finishing=TakeEnd.Save;
        var original=_activeSource;
        var originalId=_armedSource;
        bool cameraWasEnabled=_camera;
        RecordedClip? discarded=null;
        _muted = _compact = false;
        _settings.Save();
        var selected = _selection;
        _selection = null;
        Native.UnregisterHotKey(_hwnd,Native.CancelKey);
        _screenCapture=selected.IsDisplay;
        Render(false);
        EnsureRecordingBar(true);
        _canExclude=selected.IsDisplay && ExcludeRecordingBar();
        if(selected.IsDisplay && !_canExclude)
        {
            // Never silently hide the only visible way to stop a recording.
            // MB_YESNO | MB_ICONWARNING | MB_DEFBUTTON2, default to cancel.
            int answer=MessageBox(_hwnd,Ui("Windows 暂时无法把录制条排除在画面外。继续后录制条可能会出现在视频里。\n\n是否保留录制条并继续？选“否”可改录单个窗口。"),
                Ui("BaiCut · 屏幕录制"),0x134);
            if(_closing)return;
            if(answer!=6){_screenCapture=false; Reset();return;}
        }
        BindLiveKeys();
        try
        {
            if(original==null || !originalId.Matches(Identity(original,_crop)))
                throw new InvalidOperationException(Ui("录制对象已改变，请重新选择。"));
            if(_settings.Codec==CaptureCodec.ProRes422&&!ProductionCapture.Available)
                throw new InvalidOperationException(Ui("请安装完整的 ProRes 组件。"));
            bool soundOn=CaptureSound(selected.IsDisplay);
            var sound = _phone ? PhoneInput.Sound(_phoneAudio,_microphone)
                : (System:soundOn, OnlyApplication:soundOn && _settings.OnlyAppAudio, Microphone:_microphone);
            var options = new RecordingOptions(_settings.Folder, _settings.Fps, _settings.Resolution,
                !_phone && _settings.Cursor && !_settings.EditablePointer, sound.System, sound.Microphone)
            {
                Codec=_settings.Codec,UseSystemGpu=_settings.UseSystemGpu,CompactWindow=_settings.CompactWindow,
                Crop=_crop,KeepStems=sound.System && sound.Microphone,Title=_takeTitle,
                Hidden=selected.IsDisplay?HiddenParts:DesktopParts.None,
                SelectedApplicationOnly=sound.OnlyApplication,MicrophoneId=_audioEndpoint
            };
            if (Program.Inspect != null)
                options = new RecordingOptions(Program.Inspect, _settings.Fps, _settings.Resolution, false){Title=_takeTitle,Codec=_settings.Codec,CompactWindow=_settings.CompactWindow};
            var capture = _session = new RecordingSession(selected, options);
            await StartExtras();
            var takeStarted=DateTimeOffset.Now;
            var clip = await capture.RunAsync();
            clip = await SaveExtras(clip);
            if (_markers.Count > 0)
            {
                try
                {
                    string markerPath = Path.ChangeExtension(clip.Path, ".markers.txt");
                    using var stream = new FileStream(markerPath, FileMode.CreateNew, FileAccess.Write);
                    using var output = new StreamWriter(stream, new System.Text.UTF8Encoding(true));
                    for (int i = 0; i < _markers.Count; i++)
                        output.WriteLine(UiF($"{_markers[i]:hh\\:mm\\:ss\\.fff}  标记 {i + 1}"));
                }
                catch (Exception) { clip = clip with { Warning = Ui("视频已保存，时间标记文件未写入。") }; }
            }
            if (Program.Inspect != null) Program.Trace($"Saved {clip.Duration.Ticks} {clip.Submitted} {clip.Dropped} {clip.Skipped}");
            if(clip.EndAction!=TakeEnd.Save)
            {
                discarded=clip;
                _last=null;
                if(Program.Inspect!=null)Program.Trace($"Archived {clip.EndAction} {_flow.Generation}");
            }
            else
            {
                _takeTitle="";
                await IndexTake(clip,takeStarted);
                _last=clip;
                _metrics=DescribeTake(clip);
                _lastTakeContext=CaptureSummary(clip);
                _flow.Complete();
            }
        }
        catch (OperationCanceledException) { _flow.Reset(); }
        catch (Exception error)
        {
            _flow.Reset();
            _message = Explain(error);
            _sheet = Sheet.Error;
        }
        finally
        {
            await ReleaseExtras();
            _session = null;
            if (_canExclude) Native.SetWindowDisplayAffinity(_hwnd, 0);
            _canExclude = _screenCapture = false;
            _compact = false;
            UnbindKeys();
            if (_closeAfterSave && _sheet != Sheet.Error) Quit();
            else if (!_closing)
            {
                _closeAfterSave = false;
                _toast = null;
                if(discarded!=null)
                {
                    _flow.Reset();
                    _sheet=Sheet.None;
                    _markers.Clear();
                    if(discarded.Warning!=null)
                    {
                        ShowError(Ui("已移入 BaiCut 回收站，未继续录制。")+discarded.Warning);
                    }
                    else if(discarded.EndAction==TakeEnd.Restart && original!=null)
                        Retake(original,selected,originalId,cameraWasEnabled);
                    else
                    {
                        _takeTitle="";
                        Toast(Ui("本次录制已移入 BaiCut 回收站"));
                    }
                }
                else
                {
                    Activate();
                    Render();
                    if (Program.Inspect == null && Phase == RecorderPhase.Review && _last != null && _finishing==TakeEnd.Save)
                    {
                        if(_settings.BoardAfterTake)OpenRecordedBoard();
                        else if(_settings.OpenAfterTake)OpenEditor(_last.Path);
                    }
                }
            }
        }
    }

    private void Pause()
    {
        if (_session == null || _session.Stopping || !_flow.TogglePause()) return;
        if (Program.Inspect != null) Program.Trace($"Toggle {Phase} {_session.Elapsed.Ticks} {Stopwatch.GetTimestamp()}");
        if (Phase == RecorderPhase.Paused) _session.Pause();
        else _session.Resume();
        if (_cameraTake != null && _stoppingCamera == null)
            _ = _cameraTake.SetPaused(Phase == RecorderPhase.Paused);
        _sheet = Sheet.None;
        _toast = null;
        Render(false);
    }

    private void Stop()=>FinishTake(TakeEnd.Save,_flow.Generation);

    private void AskToFinish(TakeEnd intent)
    {
        if(Phase is not (RecorderPhase.Live or RecorderPhase.Paused) || _session?.Stopping==true)return;
        _confirmation=intent;
        _confirmationId=_flow.Generation;
        _sheet=Sheet.ConfirmTake;
        _toast=null;
        Render();
    }

    private void FinishTake(TakeEnd intent,long generation)
    {
        if(generation!=_flow.Generation)return;
        if(intent!=TakeEnd.Save && (_sheet!=Sheet.ConfirmTake || _confirmation!=intent ||
            generation!=_confirmationId || Phase is not (RecorderPhase.Live or RecorderPhase.Paused) ||
            _session?.TryFinish(intent)!=true))return;
        if (!_flow.Finish(generation,intent)) return;
        _finishing=intent;
        if(intent==TakeEnd.Save)_session?.Stop();
        StopExtras(_session?.IsLive == true);
        if (Program.Inspect != null) Program.Trace($"Stop {_session?.Elapsed.Ticks} {Stopwatch.GetTimestamp()}");
        _compact = false;
        _sheet = Sheet.None;
        _toast = null;
        Render();
    }

    private static string Explain(Exception error) => error switch
    {
        UnauthorizedAccessException => Ui("无法访问录制目标或保存位置，请检查权限并重试。"),
        IOException => Ui("无法写入文件，请检查保存目录和磁盘剩余空间。"),
        NotSupportedException => error.Message,
        TimeoutException => error.Message,
        ArgumentOutOfRangeException => Ui("当前画面尺寸不可用，请先还原窗口。"),
        InvalidOperationException => error.Message,
        _ => UiF($"当前目标或编码器不可用，请还原窗口或将画质调整到 720p、30 帧后重试。错误码 0x{error.HResult:X8}")
    };

    private void ShowError(string text)
    {
        _message = text;
        _toast = null;
        _sheet = Sheet.Error;
        Render();
    }
}

using System.Diagnostics;
using System.Text.Json;
using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Dispatching;

namespace BaiCut.Desktop;

internal sealed record CameraSync(long Offset, long ScreenLength);

internal sealed partial class RecorderWindow
{
    private bool _camera, _wasDown;
    private DeviceTake? _cameraTake;
    private Task<string?>? _stoppingCamera;
    private long _startedCamera, _offset;
    private readonly List<MotionPoint> _focus = [];
    private DispatcherQueueTimer? _clickTimer;

    private async Task StartExtras()
    {
        _focus.Clear();
        _offset = 0;
        _stoppingCamera = null;
        if (Program.Inspect != null) return;
        if (_camera)
        {
            _cameraTake = new DeviceTake();
            try
            {
                await _cameraTake.Start(_settings.Folder, true, false, () => _session == null || _session.Stopping);
                _startedCamera = Stopwatch.GetTimestamp();
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                throw new InvalidOperationException("摄像头启动失败。请检查设备权限，或关闭摄像头后重试。" + ex.Message, ex);
            }
        }
        if (_session == null || _session.Stopping) throw new OperationCanceledException();
        if (!_settings.AutoFocus) return;
        _wasDown = true;
        _clickTimer = DispatcherQueue.CreateTimer();
        _clickTimer.Interval = TimeSpan.FromMilliseconds(14);
        _clickTimer.Tick += RecordClick;
        _clickTimer.Start();
    }

    private void RecordClick(DispatcherQueueTimer timer, object args)
    {
        if (_session is not { IsLive: true, Stopping: false } capture || Phase != RecorderPhase.Live ||
            _activeSource == null || _focus.Count >= 10000) { _wasDown = true; return; }
        bool down = Native.PrimaryButtonDown(), pressed = down && !_wasDown;
        _wasDown = down;
        if (pressed && Native.TryCapturePoint(_activeSource, _crop, out double x, out double y))
            _focus.Add(new(EditSession.Ticks(capture.Elapsed), x, y));
    }

    private void StopExtras(bool keep)
    {
        if (_clickTimer != null)
        {
            _clickTimer.Stop();
            _clickTimer.Tick -= RecordClick;
            _clickTimer = null;
        }
        if (_cameraTake != null && _startedCamera != 0)
            _stoppingCamera ??= _cameraTake.Stop(keep);
    }

    private static async Task WriteExtras<T>(string path, T value)
    {
        await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, true);
        await JsonSerializer.SerializeAsync(file, value, JsonSerializerOptions.Web);
    }

    private async Task<RecordedClip> SaveExtras(RecordedClip clip)
    {
        StopExtras(true);
        var warnings = new List<string>();
        if (clip.Warning != null) warnings.Add(clip.Warning);
        if (_stoppingCamera != null)
        {
            try
            {
                var path = await _stoppingCamera;
                if (path == null || _cameraTake?.Failure != null) throw new InvalidOperationException();
                File.Move(path, Path.ChangeExtension(clip.Path, ".camera.mp4"));
                await WriteExtras(Path.ChangeExtension(clip.Path, ".camera.json"),
                    new CameraSync(_offset, EditSession.Ticks(clip.Duration)));
            }
            catch (Exception) { warnings.Add("录屏已保存，摄像头未能自动叠加。请在保存目录中检查独立文件。"); }
        }
        if (_focus.Count > 0)
        {
            try { await WriteExtras(Path.ChangeExtension(clip.Path, ".focus.json"), _focus); }
            catch (Exception) { warnings.Add("点击位置未能保存。"); }
        }
        return clip with { Warning = warnings.Count == 0 ? null : string.Join(" ", warnings) };
    }

    private async Task ReleaseExtras()
    {
        StopExtras(false);
        try
        {
            if (_stoppingCamera != null) await _stoppingCamera;
            else if (_cameraTake != null) await _cameraTake.Stop(false);
        }
        catch (Exception) { }
        _cameraTake = null;
        _stoppingCamera = null;
        _startedCamera = 0;
        _activeSource = null;
        _focus.Clear();
        _settings.AutoFocus = false;
        _camera = false;
    }
}

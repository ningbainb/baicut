using System.Diagnostics;
using System.Text.Json;
using BaiCut.Core;
using BaiCut.Media.Windows;

namespace BaiCut.Desktop;

internal sealed record CameraSync(long Offset, long ScreenLength, int Shape=1, PortraitBackground Background=PortraitBackground.Original);

internal sealed partial class RecorderWindow
{
    private bool _camera;
    private DeviceTake? _cameraTake;
    private Task<string?>? _stoppingCamera;
    private long _startedCamera, _offset;
    private PointerSampler? _pointerCapture;

    private async Task StartExtras()
    {
        await _preview.Stop().WaitAsync(TimeSpan.FromSeconds(5));
        if(_session==null || _session.Stopping)throw new OperationCanceledException();
        _offset = 0;
        _stoppingCamera = null;
        if (Program.Inspect != null || _phone) return;
        if (_camera)
        {
            _cameraTake = new DeviceTake();
            try
            {
                await _cameraTake.Start(_settings.Folder,true,false,()=>_session==null || _session.Stopping,_videoEndpoint,fullHd:_cameraHd,codec:_settings.Codec,mirror:_inputMirror,preferRate:_settings.PreferCameraRate);
                _startedCamera = Stopwatch.GetTimestamp();
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                throw new InvalidOperationException(Ui("摄像头启动失败。请检查设备权限，或关闭摄像头后重试。") + ex.Message, ex);
            }
        }
        if (_session == null || _session.Stopping) throw new OperationCanceledException();
        if (!_settings.EditablePointer && !KeyboardHints) return;
        if (_activeSource == null) throw new InvalidOperationException(Ui("没有可录制的指针目标。"));
        _pointerCapture = PointerSampler.Start(_session, _activeSource, _crop, !_phone&&_settings.KeyboardHints, !_phone&&_settings.TypingHints);
    }

    private void StopExtras(bool keep)
    {
        EndBubble();
        _pointerCapture?.Stop();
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
                File.Move(path,Path.ChangeExtension(clip.Path,".camera"+Path.GetExtension(path)));
                if(_cameraTake is {DroppedFrames:>0} device)
                    warnings.Add(UiF($"摄像头队列丢弃 {device.DroppedFrames} 帧。"));
                await WriteExtras(Path.ChangeExtension(clip.Path, ".camera.json"),
                    new CameraSync(_offset, EditSession.Ticks(clip.Duration),_settings.CameraShape,_settings.CameraBackground));
            }
            catch (Exception) { warnings.Add(Ui("录屏已保存，摄像头未能自动叠加。请在保存目录中检查独立文件。")); }
        }
        PointerHistory? history = null;
        if (_pointerCapture != null)
        {
            try { history = await _pointerCapture.Result; }
            catch (Exception) { warnings.Add(Ui("鼠标轨迹未能采集，已保留录屏。")); }
        }
        if (_settings.EditablePointer && history?.Samples.Count > 0)
        {
            try
            {
                await WriteExtras(Path.ChangeExtension(clip.Path, ".cursor.json"), new PointerRecording(history.Samples.ToArray(), _settings.Tracking ?? LensMode.Clicks,Glide:true));
                if (history.Samples.Count == PointerPath.Maximum) warnings.Add(Ui("移动轨迹已达上限，后半段须手动补充光标。"));
            }
            catch (Exception) { warnings.Add(Ui("独立光标文件未能写入。")); }
        }
        if (_settings.EditablePointer && history?.Clicks.Count > 0)
        {
            try { await WriteExtras(Path.ChangeExtension(clip.Path, ".focus.json"), history.Clicks); }
            catch (Exception) { warnings.Add(Ui("点击位置未能保存。")); }
        }
        if (KeyboardHints && _pointerCapture?.Keys is { Count: > 0 } keys)
        {
            try { await WriteExtras(Path.ChangeExtension(clip.Path, ".keys.json"), keys); }
            catch (Exception) { warnings.Add(Ui("键盘提示文件未能写入。")); }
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
        if (_pointerCapture != null)
        {
            try { await _pointerCapture.DisposeAsync(); } catch (Exception) { }
            _pointerCapture = null;
        }
        _camera = false;
    }
}

using BaiCut.Core;
using Windows.Media.Capture;
using Windows.Media.Effects;
using Windows.Media.Devices;
using Windows.Media.MediaProperties;
using Windows.Storage;

namespace BaiCut.Media.Windows;

/// <summary>One explicitly requested local microphone or camera take. Device lifetime is limited to this take.</summary>
public sealed class DeviceTake : IAsyncDisposable
{
    private readonly MediaCapture _device = new();
    private EventWaitHandle? _captureMarker;
    private CameraRate? _rate;
    private ProductionCapture.CameraPipe? _maker;
    public int DroppedFrames=>_maker?.Dropped??0;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private string? _path;
    private bool _recording, _paused, _disposed, _created,_withMicrophone;
    public string? Failure { get; private set; }

    public async Task Start(string folder, bool camera, bool microphone, Func<bool>? canceled = null,
        string? videoId = null, string? audioId = null, bool fullHd = false, CaptureCodec codec=CaptureCodec.H264, bool mirror=false,bool preferRate=false)
    {
        if (!camera && !microphone) throw new ArgumentException("需要选择输入设备。");
        if (_disposed || _path != null) throw new InvalidOperationException();
        Directory.CreateDirectory(folder);
        _device.Failed += (_, e) => Failure = e.Message;
        _device.RecordLimitationExceeded += _ => Failure = "设备已达到录制时长限制。";
        bool production=camera&&codec==CaptureCodec.ProRes422;
        var request = new MediaCaptureInitializationSettings
        {
            MemoryPreference=production?MediaCaptureMemoryPreference.Cpu:MediaCaptureMemoryPreference.Auto,
            StreamingCaptureMode = camera ? (microphone&&!production ? StreamingCaptureMode.AudioAndVideo : StreamingCaptureMode.Video) : StreamingCaptureMode.Audio
        };
        if (camera && !string.IsNullOrEmpty(videoId)) request.VideoDeviceId = videoId;
        if (microphone && !production && !string.IsNullOrEmpty(audioId)) request.AudioDeviceId = audioId;
        await _device.InitializeAsync(request);
        if (_disposed) throw new ObjectDisposedException(nameof(DeviceTake));
        if (canceled?.Invoke() == true) throw new OperationCanceledException();
        if(camera && mirror && !production)
        {
            var effect=new VideoTransformEffectDefinition{Mirror=MediaMirroringOptions.Horizontal};
            await _device.AddVideoEffectAsync(effect,MediaStreamType.VideoRecord);
        }
        string tag = camera ? "摄像头" : "旁白";
        string extension = production ? ".mov" : camera ? ".mp4" : ".m4a";
        _path = Path.Combine(folder, $"BaiCut {tag} {DateTime.Now:yyyy-MM-dd HH-mm-ss}-{Guid.NewGuid().ToString("N")[..8]}{extension}");
        using (File.Open(_path, FileMode.CreateNew, FileAccess.Write)) { _created = true; }
        if(production)
        {
            var config=new RecordingOptions(folder,30,fullHd?1080:720,Cursor:false,Microphone:microphone)
                {Codec=codec,MicrophoneId=audioId};
            if(preferRate)_rate=CameraRate.Acquire(_device.VideoDeviceController);
            _captureMarker=CaptureActivity.Announce();
            _maker=await ProductionCapture.CameraPipe.Record(_device,_path,config,mirror,message=>Failure=message,canceled);
            _withMicrophone=microphone;_recording=true;
            return;
        }
        var file = await StorageFile.GetFileFromPathAsync(_path);
        var quality=fullHd?VideoEncodingQuality.HD1080p:VideoEncodingQuality.HD720p;
        var profile=!camera?MediaEncodingProfile.CreateM4a(AudioEncodingQuality.High):
            codec==CaptureCodec.Hevc?MediaEncodingProfile.CreateHevc(quality):MediaEncodingProfile.CreateMp4(quality);
        if (!microphone) profile.Audio = null;
        if (canceled?.Invoke() == true) throw new OperationCanceledException();
        var rate=camera&&preferRate?CameraRate.Acquire(_device.VideoDeviceController):null;
        try
        {
            await _device.StartRecordToStorageFileAsync(profile,file);
            _rate=rate;rate=null;
        }
        catch(Exception error) when(camera && codec==CaptureCodec.Hevc && error is not (UnauthorizedAccessException or IOException or OperationCanceledException))
        {
            throw new NotSupportedException("设备无法开始 HEVC 录制，请尝试 H.264 或较低分辨率。",error);
        }
        finally{rate?.Dispose();}
        if(camera)_captureMarker=CaptureActivity.Announce();
        _withMicrophone=microphone;
        _recording = true;
    }

    public Task FollowPrompt(bool chinese,Func<int> revision,Action<string> heard,CancellationToken token)
    {
        if(!_recording || _disposed || !_withMicrophone)throw new InvalidOperationException("录音未开启");
        if(_maker!=null)return _maker.Follow(chinese,revision,heard,token);
        string input=_device.MediaCaptureSettings.AudioDeviceId;
        return Task.Run(()=>SpeechReader.FollowPrompt(PrompterAudio.Read(input,revision),chinese,heard,token,revision),token);
    }

    public global::Windows.Media.Core.MediaSource? Preview()
    {
        if (!_recording || _disposed) return null;
        return DevicePreview.ColorSource(_device);
    }

    public async Task SetPaused(bool paused)
    {
        await _gate.WaitAsync();
        try
        {
            if (!_recording || _disposed || paused == _paused) return;
            if(_maker!=null)_maker.Pause(paused,RecordingSession.Now);
            else if (paused) await _device.PauseRecordAsync(MediaCapturePauseBehavior.RetainHardwareResources);
            else await _device.ResumeRecordAsync();
            _paused = paused;
        }
        catch (Exception ex) { Failure = ex.Message; }
        finally { _gate.Release(); }
    }

    public async Task<string?> Stop(bool keep = true)
    {
        await _gate.WaitAsync();
        try
        {
            if (_disposed) return null;
            try
            {
                if (_recording)
                {
                    _recording=false;
                    if(_maker!=null)await _maker.DisposeAsync();
                    else await _device.StopRecordAsync();
                }
            }
            finally
            {
                _disposed = true;
                _rate?.Dispose();_rate=null;
                _captureMarker?.Dispose();
                _device.Dispose();
            }
            if (!_created || string.IsNullOrEmpty(_path)) return null;
            if (!keep || new FileInfo(_path).Length == 0)
            {
                File.Delete(_path);
                return null;
            }
            return _path;
        }
        finally { _gate.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        if (!_disposed) await Stop();
    }
}

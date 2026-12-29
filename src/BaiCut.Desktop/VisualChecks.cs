#if BAICUT_DIAGNOSTICS
using BaiCut.Core;
using BaiCut.Media.Windows;

namespace BaiCut.Desktop;

internal sealed partial class RecorderWindow
{
    private async Task InspectAsync(string folder)
    {
        try
        {
            async Task Save(string name)
            {
                Render(false);
                await Task.Delay(185);
                await Inspection.SaveAsync(_root, folder, name);
            }

            await Task.Delay(350);
            Program.Trace($"Display affinity = {_canExclude}, DPI = {_scale}");
            await Save("window");
            _settings.SystemAudio = true;
            SwitchMode(1);
            await Save("screen");
            _sheet = Sheet.Settings;
            await Save("settings");
            _sheet = Sheet.None;
            _settings.Screen = false;
            _choices = [new(0, 0, false, "BaiCut · 录制测试", "1920 × 1080"), new(0, 0, false, "项目说明", "1280 × 720")];
            Pick();
            await Save("targets");
            Dismiss();
            _flow.Begin();
            _flow.Arm();
            _seconds = _settings.Countdown = 3;
            _countdown.Restart();
            await Save("countdown");
            _flow.Start();
            _flow.Live();
            await Save("live");
            _flow.TogglePause();
            await Save("paused");
            _flow.TogglePause();
            _compact = true;
            await Save("mini");
            _flow.Stop();
            _compact = false;
            _flow.Complete();
            _last = new RecordedClip(Path.Combine(folder, "BaiCut.mp4"), TimeSpan.FromSeconds(6),
                new CaptureSize(1920, 1080), false, 358, 358, 0, 0, 0, null, "fixture");
            Render(false);
            await Task.Delay(1800);
            await Inspection.SaveAsync(_root, folder, "review");
            Reset();
            _settings.Dark = true;
            await Save("dark");
            _sheet = Sheet.Settings;
            await Save("dark-settings");
            Program.Trace("Completed");
        }
        catch (Exception error) { Program.Failure(error); }
        finally { Quit(); }
    }
}
#endif

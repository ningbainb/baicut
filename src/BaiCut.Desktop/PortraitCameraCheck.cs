#if BAICUT_DIAGNOSTICS
using BaiCut.Core;
using BaiCut.Media.Windows;
using Windows.Media.Core;
using Windows.Storage;

namespace BaiCut.Desktop;

internal sealed partial class RecorderWindow
{
    // Only the explicit diagnostic command may open a device. A fixture flag
    // cannot do so. Never save or inspect a screenshot of a real camera.
    private async Task InspectPortraitCamera(string folder,bool live)
    {
        using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(19));
        async Task Check(MediaSource source,CancellationToken end)
        {
            _settings.CameraBackground=PortraitBackground.Cutout;
            var bubble=_bubble=new LiveCameraWindow(this);
            try
            {
                bubble.Present(source,true);
                for(int i=0;i<90 && bubble==_bubble && bubble.MatteCount<2;i++)await Task.Delay(60,end);
                if(bubble!=_bubble||!bubble.Protected||bubble.MatteCount<2)
                    throw new InvalidOperationException("No protected AI camera frames.");
                int initial=bubble.MatteCount;
                var sample=System.Diagnostics.Stopwatch.StartNew();
                await Task.Delay(live?4300:600,end);
                int split=bubble.MatteCount;
                if(!live)await Inspection.SaveAsync((Microsoft.UI.Xaml.FrameworkElement)bubble.Content,folder,"matte-cutout");
                Program.Trace($"Cutout fps={(split-initial)/sample.Elapsed.TotalSeconds:F2} "+bubble.MatteStats);
                bubble.ChangeMatte(PortraitBackground.Blur);
                sample.Restart();
                await Task.Delay(live?4300:650,end);
                Program.Trace($"Blur fps={(bubble.MatteCount-split)/sample.Elapsed.TotalSeconds:F2} "+bubble.MatteStats);
                if(split-initial<5||bubble.MatteCount-split<5||bubble!=_bubble||!bubble.Protected)
                    throw new InvalidOperationException("Camera missed a treatment.");
                if(!live)await Inspection.SaveAsync(bubble.Content as Microsoft.UI.Xaml.FrameworkElement
                    ??throw new InvalidOperationException(),folder,"matte-bubble");
            }
            finally{EndBubble();await bubble.Released.WaitAsync(TimeSpan.FromSeconds(3));}
        }
        if(live)await DevicePreview.Camera(null,Check,stop.Token,preferRate:true);
        else
        {
            _camera=true;
            _devices=[("fake","模拟输入")];_input=InputSource.Camera;_sheet=Sheet.Input;
            _settings.CameraBackground=PortraitBackground.Blur;
            Render(false);
            await Task.Delay(220,stop.Token);
            await Inspection.SaveAsync(_root,folder,"matte-input");
            await _preview.CheckStream(folder);
            _sheet=Sheet.None;
            Render(false);
            var file=await StorageFile.GetFileFromPathAsync(Path.Combine(folder,"BaiCut.mp4"));
            using var source=MediaSource.CreateFromStorageFile(file);
            await Check(source,stop.Token);
        }
        Program.Trace("Portrait source released.");
    }
}
#endif

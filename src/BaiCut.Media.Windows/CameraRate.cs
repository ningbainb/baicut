using System.Buffers.Binary;
using Windows.Media.Devices;

namespace BaiCut.Media.Windows;

// This is a session lease. It never sets an exposure time or gain. Respect
// manual camera settings and don't touch drivers controlled by a shared client.
internal sealed class CameraRate : IDisposable
{
    private readonly VideoDeviceController _controller;
    private bool _winrt;
    private byte[]? _saved;
    private CameraRate(VideoDeviceController controller)=>_controller=controller;

    internal static CameraRate? Acquire(VideoDeviceController controller)
    {
        var scope=new CameraRate(controller);
        try
        {
            var exposure=controller.Exposure;
            if(!exposure.TryGetAuto(out bool auto)||!auto)return null;
            var priority=controller.ExposurePriorityVideoControl;
            if(priority.Supported)
            {
                if(!priority.Enabled)return null;
                scope._winrt=true;
                priority.Enabled=false;
                if(!priority.Enabled)return scope;
            }
            else if(scope.Read() is {} saved&&Value(saved)==1)
            {
                // Some UVC cameras expose the standard KS control even when
                // ExposurePriorityVideoControl.Supported is false.
                scope._saved=saved;
                scope.Write(saved,0);
                if(scope.Read() is {} applied&&Value(applied)==0)return scope;
            }
        }
        catch(Exception){ /* Optional driver feature. Camera still works in auto. */ }
        scope.Dispose();
        return null;
    }

    // ksmedia.h, PROPSETID_VIDCAP_CAMERACONTROL, KSPROPERTY_CAMERACONTROL_AUTO_EXPOSURE_PRIORITY.
    // KSPROPERTY is 24 bytes. The driver may align KSPROPERTY_CAMERACONTROL_S to 40.
    private static byte[] Key(bool write)
    {
        var property=new byte[24];
        new Guid("C6E13370-30AC-11d0-A18C-00A0C9118956").TryWriteBytes(property);
        property[16]=19;
        property[20]=(byte)(write?2:1);
        return property;
    }
    private static int Value(byte[] response)=>BinaryPrimitives.ReadInt32LittleEndian(response.AsSpan(24));
    private byte[]? Read()
    {
        var result=_controller.GetDevicePropertyByExtendedId(Key(false),null);
        return result.Status==VideoDeviceControllerGetDevicePropertyStatus.Success&&
            result.Value is byte[] {Length:36 or 40} b?b:null;
    }
    private void Write(byte[] previous,int desired)
    {
        var key=Key(true);
        var data=(byte[])previous.Clone();
        key.CopyTo(data,0);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(24),desired);
        if(_controller.SetDevicePropertyByExtendedId(key,data)!=VideoDeviceControllerSetDevicePropertyStatus.Success)
            throw new InvalidOperationException("摄像头不支持帧率优先。");
    }

    public void Dispose()
    {
        var saved=Interlocked.Exchange(ref _saved,null);
        bool restore=_winrt;
        _winrt=false;
        if(saved==null&&!restore)return;
        for(int attempt=0;attempt<2;attempt++)
        {
            try
            {
                if(restore)
                {
                    var priority=_controller.ExposurePriorityVideoControl;
                    if(!priority.Enabled)priority.Enabled=true;
                    if(priority.Enabled)return;
                }
                else
                {
                    Write(saved!,Value(saved!));
                    if(Read() is {} current&&Value(current)==Value(saved!))return;
                }
            }
            catch(Exception){ /* Stop must still release a disconnected camera. */ }
        }
        System.Diagnostics.Debug.WriteLine("Camera did not acknowledge exposure-priority restoration.");
    }
}

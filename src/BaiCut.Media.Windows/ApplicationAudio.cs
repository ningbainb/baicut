using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wasapi.CoreAudioApi.Interfaces;
using NAudio.Wave;

namespace BaiCut.Media.Windows;

// WASAPI process loopback. This class cannot open a system mix or microphone.
// Activation and the event-driven packet pump run outside the capture callback.
internal sealed class ApplicationAudio : IDisposable
{
    [StructLayout(LayoutKind.Explicit,Size=24)]
    private struct Blob
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public uint Size;
        [FieldOffset(16)] public nint Data;
    }

    [DllImport("Mmdevapi.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    private static extern int ActivateAudioInterfaceAsync(string device,in Guid id,in Blob parameters,
        [MarshalAs(UnmanagedType.Interface)]IActivateAudioInterfaceCompletionHandler callback,
        [MarshalAs(UnmanagedType.Interface)]out IActivateAudioInterfaceAsyncOperation operation);

    [ComVisible(true),ClassInterface(ClassInterfaceType.None)]
    private sealed class Completion : IActivateAudioInterfaceCompletionHandler
    {
        internal readonly TaskCompletionSource<IAudioClient> Ready=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation)
        {
            try
            {
                operation.GetActivateResult(out int status,out var service);
                Marshal.ThrowExceptionForHR(status);
                Ready.TrySetResult((IAudioClient)service);
            }
            catch(Exception ex){Ready.TrySetException(ex);}
        }
    }

    private static AudioClient Open(uint process)
    {
        if(process==0)throw new ArgumentOutOfRangeException(nameof(process));
        // AUDIOCLIENT_ACTIVATION_PARAMS = process loopback, PID, include its tree.
        var blob=new Blob{Type=65,Size=12,Data=Marshal.AllocCoTaskMem(12)};
        try
        {
            Marshal.WriteInt32(blob.Data,0,1);
            Marshal.WriteInt32(blob.Data,4,(int)process);
            Marshal.WriteInt32(blob.Data,8,0);
            var callback=new Completion();
            Marshal.ThrowExceptionForHR(ActivateAudioInterfaceAsync(@"VAD\Process_Loopback",typeof(IAudioClient).GUID,blob,
                callback,out var operation));
            var instance=callback.Ready.Task.WaitAsync(TimeSpan.FromSeconds(3)).GetAwaiter().GetResult();
            GC.KeepAlive(operation);
            return new AudioClient(instance);
        }
        finally {Marshal.FreeCoTaskMem(blob.Data);}
    }

    private readonly ManualResetEvent _end=new(false);
    private readonly Task _pump;
    private readonly TaskCompletionSource _ready=new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal ApplicationAudio(uint process,Action<short[],int> accept,Action<Exception> lost)
    {
        _pump=Task.Factory.StartNew(()=>Capture(process,accept,lost),CancellationToken.None,
            TaskCreationOptions.LongRunning,TaskScheduler.Default);
        try {_ready.Task.GetAwaiter().GetResult();}
        catch {Dispose();throw;}
    }

    private void Capture(uint process,Action<short[],int> accept,Action<Exception> lost)
    {
        try
        {
            using var signal=new AutoResetEvent(false);
            WaitHandle[] events=[_end,signal];
            using var audio=Open(process);
            audio.Initialize(AudioClientShareMode.Shared,AudioClientStreamFlags.Loopback |
                AudioClientStreamFlags.EventCallback | AudioClientStreamFlags.AutoConvertPcm,0,0,new WaveFormat(48000,16,2),Guid.Empty);
            audio.SetEventHandle(signal.SafeWaitHandle.DangerousGetHandle());
            var reader=audio.AudioCaptureClient;
            var work=new short[2*Math.Clamp(audio.BufferSize,4096,48000)];
            audio.Start();
            _ready.TrySetResult();
            try
            {
                while(WaitHandle.WaitAny(events)==1)
                {
                    while(!_end.WaitOne(0) && reader.GetNextPacketSize()>0)
                    {
                        var data=reader.GetBuffer(out int frames,out var flags);
                        try
                        {
                            if(frames<=0)break;
                            if(frames>work.Length/2)throw new InvalidDataException("Unexpected audio packet size.");
                            if((flags&AudioClientBufferFlags.Silent)!=0 || data==0)work.AsSpan(0,frames*2).Clear();
                            else Marshal.Copy(data,work,0,frames*2);
                        }
                        finally{reader.ReleaseBuffer(frames);}
                        accept(work,frames);
                    }
                }
            }
            finally {audio.Stop();}
        }
        catch(Exception ex)
        {
            if(!_ready.TrySetException(ex) && !_end.WaitOne(0))lost(ex);
        }
    }

    public void Dispose()
    {
        _end.Set();
        _pump.GetAwaiter().GetResult();
        _end.Dispose();
    }
}

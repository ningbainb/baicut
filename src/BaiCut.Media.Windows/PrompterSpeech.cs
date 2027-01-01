using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using Whisper.net;

namespace BaiCut.Media.Windows;

public static partial class SpeechReader
{
    // Studio rehearsal consumes the same chosen endpoint as the level meter.
    // It never records, opens a default input on failure or sends audio away.
    public static Task FollowPreview(string endpoint,bool chinese,Func<int> revision,Action<string> heard,
        Action<float> level,CancellationToken token)=>
        Task.Run(()=>FollowPrompt(PrompterAudio.Read(endpoint,revision,level),chinese,heard,token,revision),token);

    // One optional recognizer per take, mutually exclusive with subtitle
    // transcription. Only a single rolling buffer can be pending.
    public static async Task FollowPrompt(IAsyncEnumerable<float[]> fragments,bool chinese,Action<string> heard,CancellationToken token,Func<int>? revision=null)
    {
        // Quiet rehearsal and editing must not load Whisper or block subtitles.
        await using var input=fragments.GetAsyncEnumerator(token);
        if(!await input.MoveNextAsync().ConfigureAwait(false))return;
        int generation=revision?.Invoke()??0;
        if(!Exclusive.Wait(0))throw new InvalidOperationException("语音模型正在使用");
        try
        {
            token.ThrowIfCancellationRequested();
            string path=SpeechModelStore.ResolveModelPath()??throw new FileNotFoundException();
            using var model=WhisperFactory.FromPath(path);
            var builder=model.CreateBuilder().WithLanguage(chinese?"zh":"en")
                .WithTemperature(0).WithTemperatureInc(0).WithNoContext().WithAudioContextSize(384).WithThreads(2);
            if(chinese)builder.WithPrompt("以下是简体中文的录音，带有标点符号。");
            using var reader=builder.Build();
            bool first=true;
            do
            {
                token.ThrowIfCancellationRequested();
                if(!first)generation=revision?.Invoke()??0;
                first=false;
                if(generation<0 || generation!=(revision?.Invoke()??0))continue;
                var frame=input.Current;
                var text=new StringBuilder();
                await reader.ProcessWithUtf8HandlerAsync(frame,s=>
                {
                    if(text.Length<512)text.Append(Encoding.UTF8.GetString(s.TextUtf8));
                },token).ConfigureAwait(false);
                string result=text.ToString().Trim();
                if(!token.IsCancellationRequested && result.Length>0 && generation==(revision?.Invoke()??0))
                    heard(chinese?Simplified(result):result);
            } while(await input.MoveNextAsync().ConfigureAwait(false));
        }
        finally {Exclusive.Release();}
    }
}

// Only requested with both microphone and local following enabled. Never fall back to an unrelated default input.
internal static class PrompterAudio
{
    internal static async IAsyncEnumerable<float[]> Read(string deviceId,Func<int> revision,Action<float>? level=null,
        [EnumeratorCancellation]CancellationToken token=default)
    {
        const int hz=16000, capacity=hz*4;
        token.ThrowIfCancellationRequested();
        using var devices=new MMDeviceEnumerator();
        using var endpoint=Find(devices,deviceId)??throw new NotSupportedException("未找到当前录音输入");
        using var input=new WasapiCapture(endpoint){WaveFormat=new WaveFormat(hz,16,1)};
        var ring=new short[capacity];
        long count=0,read=0;
        int generation=-1;
        bool ended=false;
        input.DataAvailable+=(_,e)=>
        {
            int current=revision();
            if(token.IsCancellationRequested)return;
            var source=MemoryMarshal.Cast<byte,short>(e.Buffer.AsSpan(0,e.BytesRecorded));
            level?.Invoke(BaiCut.Core.InputWave.Sample(source));
            if(current<0)return;
            if(source.Length>capacity)source=source[^capacity..];
            lock(ring)
            {
                if(generation!=current){generation=current;count=0;read=0;}
                int cursor=(int)(count%capacity);
                int first=Math.Min(capacity-cursor,source.Length);
                source[..first].CopyTo(ring.AsSpan(cursor));
                source[first..].CopyTo(ring);
                count+=source.Length;
            }
        };
        input.RecordingStopped+=(_,_)=>Volatile.Write(ref ended,true);
        token.ThrowIfCancellationRequested();
        input.StartRecording();
        using var stop=token.Register(()=>{try{input.StopRecording();}catch(Exception){ }});
        var work=new short[capacity];
        var samples=new float[capacity];
        while(!token.IsCancellationRequested)
        {
            await Task.Delay(750,token).ConfigureAwait(false);
            if(Volatile.Read(ref ended))throw new IOException("本机跟行输入已关闭");
            int current=revision();
            if(current<0)continue;
            lock(ring)
            {
                if(current!=generation || count-read<hz/2 || count<hz)continue;
                read=count;
                int cursor=(int)(read%capacity);
                if(read<capacity)
                {
                    // No stale speech before a manual jump, edit or pause.
                    work.AsSpan(0,capacity-cursor).Clear();
                    ring.AsSpan(0,cursor).CopyTo(work.AsSpan(capacity-cursor));
                }
                else
                {
                    ring.AsSpan(cursor).CopyTo(work);
                    ring.AsSpan(0,cursor).CopyTo(work.AsSpan(capacity-cursor));
                }
            }
            double sum=0;
            for(int i=0;i<capacity;i++)
            {
                float value=samples[i]=work[i]/32768f;
                if(i>=capacity-hz*2)sum+=value*value;
            }
            if(current==revision() && sum>hz*2*.003*.003)yield return samples;
        }
    }

    internal static MMDevice? Find(MMDeviceEnumerator devices,string deviceId)
    {
        if(string.IsNullOrWhiteSpace(deviceId))return null;
        foreach(var endpoint in devices.EnumerateAudioEndPoints(DataFlow.Capture,DeviceState.Active))
        {
            string id=endpoint.ID;
            if(!string.IsNullOrEmpty(id) && (deviceId.Equals(id,StringComparison.OrdinalIgnoreCase) ||
               deviceId.Contains("#"+id+"#",StringComparison.OrdinalIgnoreCase)))return endpoint;
            endpoint.Dispose();
        }
        return null;
    }
}

using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using BaiCut.Core;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using static Vortice.MediaFoundation.MediaFactory;

namespace BaiCut.Media.Windows;

// A separate PCM stream gives the editor an audio clock without ever
// creating a second UHD video decoder. Requests are serialized off the UI.
public sealed class PreviewSound : IDisposable
{
    private readonly MediaStreamSource _stream;
    private readonly ExportMixer.SpanInfo[] _parts;
    private readonly BlockingCollection<Request> _queue=new(16);
    private readonly CancellationTokenSource _stop=new();
    private readonly object _gate=new();
    private readonly long _frames;
    private int _generation;
    private long _start;
    private bool _closed;
    public MediaSource Source {get;}
    private readonly record struct Request(MediaStreamSourceSampleRequest Item,
        MediaStreamSourceSampleRequestDeferral Done,int Generation,long Start);

    public static async Task<PreviewSound?> Create(EditSnapshot edit,IReadOnlyDictionary<Guid,VideoAsset> assets,
        IReadOnlyDictionary<Guid,StudioTrack> tracks,CancellationToken token)
    {
        var sfx=await InteractionAudio.Soundtrack(edit,assets,token);
        var plan=ExportMixer.Prepare(edit,assets,tracks,sfx);
        token.ThrowIfCancellationRequested();
        return plan.Length==0?null:new PreviewSound(plan,edit.Duration);
    }

    private static TimeSpan Stamp(long sample)=>TimeSpan.FromTicks(sample*TimeSpan.TicksPerSecond/48000);
    private PreviewSound(ExportMixer.SpanInfo[] plan,long duration)
    {
        _parts=plan;_frames=ExportGrid.AudioAt(duration);
        var track=new AudioStreamDescriptor(AudioEncodingProperties.CreatePcm(48000,2,16));
        _stream=new(track){CanSeek=true,Duration=Stamp(_frames),BufferTime=TimeSpan.FromMilliseconds(85)};
        _stream.Starting+=Starting;
        _stream.SampleRequested+=Requested;
        Source=MediaSource.CreateFromMediaStreamSource(_stream);
        new Thread(Pump){Name="BaiCut audio",IsBackground=true}.Start();
    }

    private void Starting(MediaStreamSource sender,MediaStreamSourceStartingEventArgs args)
    {
        var req=args.Request;
        if(req.StartPosition is not {} pos)return;
        long frame=Math.Clamp((long)Math.Round(pos.TotalSeconds*48000),0,_frames);
        lock(_gate){_generation++;_start=frame;}
        req.SetActualStartPosition(Stamp(frame));
    }

    private void Requested(MediaStreamSource sender,MediaStreamSourceSampleRequestedEventArgs args)
    {
        var request=args.Request;
        var done=request.GetDeferral();
        lock(_gate)
        {
            if(!_closed&&_queue.TryAdd(new(request,done,_generation,_start)))return;
        }
        done.Complete();
    }

    private void Pump()
    {
        bool started=false;
        try
        {
            MFStartup().CheckError();started=true;
            using var mixer=new ExportMixer(_parts,_stop.Token);
            int generation=-1;
            long cursor=0;
            foreach(var work in _queue.GetConsumingEnumerable())
            {
                try
                {
                    if(_stop.IsCancellationRequested||work.Generation!=Volatile.Read(ref _generation))continue;
                    if(generation!=work.Generation)
                    {
                        generation=work.Generation;
                        cursor=work.Start;
                        mixer.Seek(cursor);
                    }
                    if(cursor>=_frames)continue;
                    int count=(int)Math.Min(_frames-cursor,2048);
                    var bytes=new byte[count*4];
                    mixer.Read(MemoryMarshal.Cast<byte,short>(bytes.AsSpan()),_stop.Token);
                    var at=Stamp(cursor);
                    var sample=MediaStreamSample.CreateFromBuffer(bytes.AsBuffer(),at);
                    sample.Duration=Stamp(cursor+count)-at;
                    sample.KeyFrame=true;
                    sample.Discontinuous=cursor==work.Start;
                    if(generation==Volatile.Read(ref _generation))work.Item.Sample=sample;
                    cursor+=count;
                }
                finally{Complete(work.Done);}
            }
        }
        catch(Exception)
        {
            if(!_stop.IsCancellationRequested)
                try{_stream.NotifyError(MediaStreamSourceErrorStatus.Other);}catch(Exception){}
        }
        finally
        {
            lock(_gate){_closed=true;_queue.CompleteAdding();}
            while(_queue.TryTake(out var pending))Complete(pending.Done);
            _stream.Starting-=Starting;_stream.SampleRequested-=Requested;
            if(started)MFShutdown();
            _queue.Dispose();_stop.Dispose();
        }
    }

    private static void Complete(MediaStreamSourceSampleRequestDeferral done)
    {
        try{done.Complete();}catch(COMException){}catch(ObjectDisposedException){}
    }

    public void Dispose()
    {
        lock(_gate)
        {
            if(!_closed){_closed=true;_stop.Cancel();_queue.CompleteAdding();}
        }
        Source.Dispose();
    }
}

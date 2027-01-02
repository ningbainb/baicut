using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using BaiCut.Core;
using NAudio.Wave;
using Windows.Media.Editing;
using Windows.Storage;
using static Vortice.MediaFoundation.MediaFactory;
using AudioPart=BaiCut.Media.Windows.ExportMixer.SpanInfo;

namespace BaiCut.Media.Windows;

public static class AudioCalibration
{
    private static readonly ConcurrentDictionary<(string,long,long,bool),double> Gains=new();
    private const int Rate=48000;

    internal static AudioPart[] Adjust(AudioPart[] plan,CancellationToken token)
    {
        var output=new AudioPart[plan.Length];
        for(int i=0;i<plan.Length;i++)
        {
            var part=output[i]=plan[i];
            if(part.Volume==0||part.Role is null or LayerType.Audio or LayerType.Photo or LayerType.Motion)continue;
            bool system=part.Role==LayerType.SystemSound;
            if(system && plan.Any(p=>p!=part&&p.Volume>0&&p.Role!=null&&p.Begin<part.End&&p.End>part.Begin))continue;
            var file=new FileInfo(part.Path);
            var key=(file.FullName,file.Length,file.LastWriteTimeUtc.Ticks,system);
            if(Gains.Count>256)Gains.Clear();
            if(!Gains.TryGetValue(key,out var boost))
            {
                token.ThrowIfCancellationRequested();
                var analyzer=new LoudnessMeter();
                // Estimate on the original source so trimming a sentence never
                // changes its calibration. Ignore isolated clicks and silence.
                using var reader=new ExportMixer.Reader(part with{Begin=0,Offset=0,Volume=1});
                var block=new float[9600];
                for(int hop=0;hop<300;hop++)
                {
                    token.ThrowIfCancellationRequested();
                    Array.Clear(block);
                    reader.Mix(hop*4800L,block,token);
                    analyzer.Add(block);
                    if(reader.Finished)break;
                }
                boost=analyzer.Gain(system);
                Gains.TryAdd(key,boost);
            }
            output[i]=part with{Volume=part.Volume*boost};
        }
        return output;
    }

    // Render one audio-only mix for MediaComposition, whose native volume
    // control is capped at unity. The direct player streams this same mix.
    public static async Task Attach(MediaComposition sequence,EditSnapshot edit,IReadOnlyDictionary<Guid,VideoAsset> assets,
        IReadOnlyDictionary<Guid,StudioTrack>? tracks,CancellationToken token)
    {
        var sfx=await InteractionAudio.Soundtrack(edit,assets,token);
        var plan=ExportMixer.Prepare(edit,assets,tracks??new Dictionary<Guid,StudioTrack>(),sfx);
        if(plan.Length==0)return;
        var path=await Task.Run(()=>Wave(plan,edit.Duration,token),token);
        var file=await StorageFile.GetFileFromPathAsync(path);
        var replacement=await BackgroundAudioTrack.CreateFromFileAsync(file);
        foreach(var c in sequence.Clips)c.Volume=0;
        foreach(var layer in sequence.OverlayLayers)foreach(var item in layer.Overlays)item.AudioEnabled=false;
        sequence.BackgroundAudioTracks.Clear();
        sequence.BackgroundAudioTracks.Add(replacement);
    }

    private static string Wave(AudioPart[] plan,long duration,CancellationToken token)
    {
        long samples=ExportGrid.AudioAt(duration);
        if(samples>1_000_000_000)throw new NotSupportedException("音频过长，请分段调整响度。");
        var data=JsonSerializer.SerializeToUtf8Bytes(new{duration,parts=plan.Select(p=>new{p,stamp=File.GetLastWriteTimeUtc(p.Path).Ticks})});
        string key=Convert.ToHexString(SHA256.HashData(data));
        string folder=Path.Combine(AppStorage.Home,"SoundCache");
        Directory.CreateDirectory(folder);
        string dest=Path.Combine(folder,"mix-"+key+".wav");
        if(File.Exists(dest))return dest;
        string tmp=Path.Combine(folder,Guid.NewGuid().ToString("N")+".tmp");
        if(new DriveInfo(Path.GetPathRoot(folder)!).AvailableFreeSpace<4*samples+(256L<<20))
            throw new IOException("没有足够的临时空间处理声音。");
        MFStartup().CheckError();
        try
        {
            using(var output=new WaveFileWriter(tmp,new WaveFormat(Rate,16,2)))
            using(var mixer=new ExportMixer(plan,token))
            {
                short[] pcm=new short[4096];
                for(long n=0;n<samples;n+=2048)
                {
                    token.ThrowIfCancellationRequested();
                    int count=(int)Math.Min(samples-n,2048)*2;
                    mixer.Read(pcm.AsSpan(0,count),token);
                    output.WriteSamples(pcm,0,count);
                }
            }
            try{File.Move(tmp,dest);}catch(IOException)when(File.Exists(dest)){}
            foreach(var candidate in new DirectoryInfo(folder).EnumerateFiles("mix-*.wav")
                .Where(x=>x.Name.Length==72).OrderByDescending(x=>x.LastWriteTimeUtc).Skip(3))
                try{if(candidate.FullName!=dest)candidate.Delete();}catch(IOException){}
            return dest;
        }
        finally{MFShutdown();if(File.Exists(tmp))File.Delete(tmp);}
    }
}

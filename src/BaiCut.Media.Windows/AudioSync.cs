using BaiCut.Core;
using static Vortice.MediaFoundation.MediaFactory;

namespace BaiCut.Media.Windows;

public sealed record SyncAudio(float[] Main,float[] Angle,long Nominal,SoundMatch? Match);

public static partial class EditorMedia
{
    // Reuse the exporter's timestamp-aware AAC preroll and 48 kHz mixer.
    // Only a small PCM block and two 200 Hz envelopes survive each read.
    public static Task<SyncAudio> AlignAudio(string source,long start,long length,string angle,long nominal,
        long available,CancellationToken token) => Task.Run(()=>
    {
        if(start<0 || length<=0 || length>AngleSync.Window || nominal<0 || nominal>=available)
            throw new InvalidDataException("声音对齐范围无效。");
        token.ThrowIfCancellationRequested();
        MFStartup().CheckError();
        try
        {
            long begin=Math.Max(0,nominal-AngleSync.Limit);
            long end=Math.Min(available,nominal+length+AngleSync.Limit);
            const int stereo=240*2;
            var buffer=new float[stereo*32];
            float[] Read(string path,long at,long time)
            {
                int bins=checked((int)(time/AngleSync.Step));
                var levels=new float[bins];
                using var reader=new ExportMixer.Reader(new(path,0,(long)bins*240,ExportGrid.AudioAt(at),1));
                for(int i=0;i<bins;i+=32)
                {
                    token.ThrowIfCancellationRequested();
                    int n=Math.Min(32,bins-i);
                    var pcm=buffer.AsSpan(0,n*stereo);
                    pcm.Clear();
                    reader.Mix((long)i*240,pcm,token);
                    for(int j=0;j<n;j++)
                    {
                        double energy=0;
                        foreach(float value in pcm.Slice(j*stereo,stereo))energy+=value*value;
                        levels[i+j]=(float)(Math.Sqrt(energy/stereo)/32768);
                    }
                }
                return levels;
            }
            var a=Read(source,start,length);
            var b=Read(angle,begin,end-begin);
            return new SyncAudio(a,b,nominal-begin,AngleSync.Match(a,b,nominal-begin,token));
        }
        finally{MFShutdown().CheckError();}
    },token);
}

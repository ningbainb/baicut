using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using BaiCut.Core;
using Vortice.DXGI;

namespace BaiCut.Media.Windows;

public static partial class EditorMedia
{
    // Optional local FFmpeg. Do not send a crop, caption, retimed audio,
    // mixed overlay or Windows video effect down this single-stream path.
    private static async Task<bool> VendorCut(VideoAsset input,EditSnapshot state,CaptureSize size,
        ExportSettings format,string tmp,IProgress<double>? progress,IProgress<string>? route,CancellationToken stop)
    {
        if(ClipRenderer.Tool is not { } tool || state.Clips.Count!=1 || !ExportPlan.Clean(state) ||
            !LocalFrames.IsMovie(input.Path) || size.Width!=input.Width || size.Height!=input.Height ||
            Math.Abs(input.Fps-format.Fps)>.001 || input.Path.StartsWith(@"\\",StringComparison.Ordinal))return false;
        string probe=Path.Combine(Path.GetDirectoryName(tool)!,"ffprobe.exe");
        if(!File.Exists(probe) || File.Exists(tmp))return false;
        string? encoder=null;
        using(var factory=DXGI.CreateDXGIFactory2<IDXGIFactory6>(false))
        {
            for(uint i=0;i<16;i++)
            {
                if(factory.EnumAdapterByGpuPreference<IDXGIAdapter1>(i,GpuPreference.HighPerformance,out var board).Failure || board==null)break;
                using(board)
                {
                    var desc=board.Description1;
                    if((desc.Flags&(AdapterFlags.Remote|AdapterFlags.Software))!=0)continue;
                    encoder=desc.VendorId switch{0x10de=>"nvenc",0x1002=>"amf",0x8086=>"qsv",_=>null};
                    if(encoder!=null)break;
                }
            }
        }
        if(encoder==null)return false;
        string codec=format.Codec==ExportCodec.Hevc?"hevc":"h264";
        var clip=state.Clips[0];
        static string Seconds(long ticks)=>EditSession.Time(ticks).TotalSeconds.ToString("0.0000000",CultureInfo.InvariantCulture);
        static ProcessStartInfo Tool(string exe)=>new(exe){CreateNoWindow=true,UseShellExecute=false,RedirectStandardOutput=true};
        static void Add(ProcessStartInfo start,params string[] args){foreach(var arg in args)start.ArgumentList.Add(arg);}
        async Task<bool> Inspect(string file,bool output)
        {
            var info=Tool(probe);
            Add(info,"-v","quiet","-protocol_whitelist","file,pipe","-show_entries",
                "stream=codec_type,codec_name,width,height,start_time,duration,channels,pix_fmt,color_transfer,sample_aspect_ratio,nb_frames:stream_side_data=rotation","-of","json",file);
            using var process=Process.Start(info)??throw new IOException();
            using var registration=stop.Register(()=>Cancel(process));
            string json=await process.StandardOutput.ReadToEndAsync(stop).ConfigureAwait(false);
            await process.WaitForExitAsync(stop).ConfigureAwait(false);
            if(process.ExitCode!=0 || json.Length>65536)return false;
            using var doc=JsonDocument.Parse(json);
            var streams=doc.RootElement.GetProperty("streams");
            if(streams.GetArrayLength()!=(input.HasAudio?2:1))return false;
            var video=streams[0];
            string Field(JsonElement stream,string key)=>stream.TryGetProperty(key,out var value)?value.ToString():"";
            double Number(JsonElement stream,string key)=>double.TryParse(Field(stream,key),CultureInfo.InvariantCulture,out double n)?n:double.NaN;
            bool ValidTiming(JsonElement stream)=>Math.Abs(Number(stream,"start_time"))<.003 &&
                Math.Abs(Number(stream,"duration")-EditSession.Time(output?state.Duration:input.Duration).TotalSeconds)<.035;
            if(Field(video,"codec_type")!="video" || !ValidTiming(video) || Field(video,"pix_fmt")!="yuv420p" ||
               Field(video,"color_transfer") is "smpte2084" or "arib-std-b67" ||
               Field(video,"sample_aspect_ratio") is not ("1:1" or "" or "N/A") ||
               Number(video,"width")!=size.Width || Number(video,"height")!=size.Height ||
               video.TryGetProperty("side_data_list",out var sides) && sides.EnumerateArray().Any(r=>Field(r,"rotation") is not ("" or "0")))return false;
            if(input.HasAudio && (Field(streams[1],"codec_type")!="audio" || !ValidTiming(streams[1]) ||
                Field(streams[1],"channels") is not ("1" or "2") ||
                output && Field(streams[1],"codec_name")!="aac"))return false;
            return output?Field(video,"codec_name")==codec &&
                Math.Abs(Number(video,"nb_frames")-format.Fps*EditSession.Time(state.Duration).TotalSeconds)<1.1:
                Field(video,"codec_name") is "h264" or "hevc";
        }

        static void Cancel(Process child){try{if(!child.HasExited)child.Kill(true);}catch(Exception){}}
        if(!await Inspect(input.Path,false))return false;
        var start=Tool(tool);
        Add(start,"-nostdin","-n","-v","quiet","-nostats","-progress","pipe:1","-threads","4",
            "-ss",Seconds(clip.Start),"-protocol_whitelist","file,pipe","-i",input.Path,"-t",Seconds(clip.Length),
            "-map","0:v:0","-map","0:a:0?","-map_metadata","-1","-map_chapters","-1","-c:v",codec+"_"+encoder);
        if(encoder=="amf")Add(start,"-usage","lowlatency","-quality","balanced");
        else Add(start,"-preset",encoder=="nvenc"?"p4":"faster");
        var bitrate=Math.Clamp((long)size.Width*size.Height*format.Fps/9,1500000,56000000);
        Add(start,"-r",format.Fps.ToString(),"-fps_mode","cfr","-b:v",bitrate.ToString(CultureInfo.InvariantCulture),
            "-g",format.Fps.ToString(),"-c:a","aac","-ar","48000","-b:a","192k","-threads","2",tmp);
        route?.Report(encoder switch{"nvenc"=>"NVIDIA NVENC","amf"=>"AMD AMF",_=>"Intel QSV"});
        using var child=Process.Start(start)??throw new IOException();
        using var cancel=stop.Register(()=>Cancel(child));
        try
        {
            while(await child.StandardOutput.ReadLineAsync(stop).ConfigureAwait(false) is { } line)
                if(line.StartsWith("out_time_us=",StringComparison.Ordinal) && long.TryParse(line.AsSpan(12),out long time))
                    progress?.Report(Math.Clamp(time*9d/clip.Length,0,99));
            await child.WaitForExitAsync(stop).ConfigureAwait(false);
            stop.ThrowIfCancellationRequested();
            return child.ExitCode==0 && await Inspect(tmp,true);
        }
        finally
        {
            if(!child.HasExited){Cancel(child);await child.WaitForExitAsync().ConfigureAwait(false);}
        }
    }
}

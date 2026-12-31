using System.Diagnostics;
using System.Text.Json;
using BaiCut.Core;
using BaiCut.Media.Windows;

namespace BaiCut.Probe;

internal static class ExportChecks
{
    internal static async Task<int> Run(string folder)
    {
        var source=await VideoAsset.Load(Path.Combine(folder,"sample.mp4")).ConfigureAwait(false);
        var assets=new Dictionary<Guid,VideoAsset>{{source.Id,source}};
        foreach(var type in new[]{"original","cut","follow","layer"})
        foreach (var mode in type == "cut" ? new[] {"compat", "system", "auto"} : new[] {"compat", "auto"})
        {
            bool accelerated = mode != "compat";
            string name = type + "-" + mode;
            if (File.Exists(Path.Combine(folder, name + ".mp4")))
                throw new IOException("Please use a fresh export comparison directory.");
            var session=new EditSession(source.Id,source.Duration);
            var tracks=new Dictionary<Guid,StudioTrack>();
            if(type!="original" && !session.Trim(36000,72000))throw new InvalidOperationException("Trim failed");
            if(type=="follow")session.SetPointerLook(new(LensMode.Fixed,155));
            if(type=="layer")
            {
                session.SetText(new("合成画面"));
                var id=Guid.NewGuid();
                tracks[id]=await StudioTrack.Load(source.Path,LayerType.Video);
                session.SetLayer(new(id,LayerType.Video,0,session.Current.Duration,9000,0));
            }
            var message=new Status();
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(2));
            var watch=Stopwatch.StartNew();
            await EditorMedia.Export(session.Current,assets,1080,60,folder,name,null,timeout.Token,tracks,
                ExportCodec.H264,accelerated,message,vendor:mode=="auto");
            Console.WriteLine(JsonSerializer.Serialize(new{name,ms=watch.ElapsedMilliseconds,mode=message.Mode}));
        }
        return 0;
    }
    private sealed class Status:IProgress<string>
    {
        public string Mode="";
        public void Report(string text)=>Mode=text;
    }
}

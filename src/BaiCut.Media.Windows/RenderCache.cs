using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using BaiCut.Core;
using Vortice.MediaFoundation;
using static Vortice.MediaFoundation.MediaFactory;

namespace BaiCut.Media.Windows;

public sealed record RenderOptions(Guid Project,int LimitGiB=8);
public readonly record struct RenderStatus(int Ready,int Total,int Reused,TimeSpan90 Span);

public static partial class EditorMedia
{
    // Keep prepared pictures outside the project. File names contain no asset
    // names. Only this version's own completed content-addressed pairs are pruned.
    private static readonly SemaphoreSlim RenderGate=new(1,1);
    private static string RenderRoot=>Path.Combine(AppStorage.Home,"Render","v1");
    private static string Folder(RenderOptions options)=>Path.Combine(RenderRoot,options.Project.ToString("N"));
    private static string Part(RenderOptions options,RenderSlice part)=>Path.Combine(Folder(options),part.Key+".mp4");

    private static IEnumerable<FileInfo> Chunks()
    {
        var root=new DirectoryInfo(RenderRoot);
        if(!root.Exists||root.Attributes.HasFlag(FileAttributes.ReparsePoint))yield break;
        foreach(var dir in root.EnumerateDirectories())
        {
            if(!Guid.TryParseExact(dir.Name,"N",out _)||dir.Attributes.HasFlag(FileAttributes.ReparsePoint))continue;
            foreach(var file in dir.EnumerateFiles("*.mp4"))
                if(file.Name.Length==68&&file.Name.AsSpan(0,64).IndexOfAnyExcept("0123456789ABCDEF")<0&&
                    !file.Attributes.HasFlag(FileAttributes.ReparsePoint))yield return file;
        }
    }

    private static void Drop(string path)
    {
        try{File.Delete(path);File.Delete(path+".sha256");}
        catch(Exception e)when(e is IOException or UnauthorizedAccessException){}
    }

    private static bool Space(RenderOptions options,long reserve,ISet<string> used)
    {
        var list=Chunks().OrderBy(f=>f.LastWriteTimeUtc).ToArray();
        long left=((long)Math.Clamp(options.LimitGiB,1,64)<<30)-list.Sum(f=>f.Length);
        long disk=new DriveInfo(Path.GetPathRoot(RenderRoot)!).AvailableFreeSpace-(2L<<30);
        if(Math.Min(left,disk)>=reserve)return true;
        foreach(var file in list)
        {
            if(used.Contains(file.FullName))continue;
            long n=file.Length;Drop(file.FullName);
            if(!File.Exists(file.FullName)){left+=n;disk+=n;}
            if(Math.Min(left,disk)>=reserve)return true;
        }
        return false;
    }

    public static long RenderBytes()=>Chunks().Sum(f=>f.Length);
    public static async Task ClearRenderCache(RenderOptions options,bool other,IEnumerable<RenderSlice>? parts=null)
    {
        await RenderGate.WaitAsync().ConfigureAwait(false);
        try
        {
            await Task.Run(()=>
            {
                var group=Folder(options);
                var selected=parts?.Select(p=>Part(options,p)).ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach(var file in Chunks())
                {
                    bool current=string.Equals(file.DirectoryName,group,StringComparison.OrdinalIgnoreCase);
                    if(current!=other && (selected==null || selected.Contains(file.FullName)))Drop(file.FullName);
                }
            }).ConfigureAwait(false);
        }
        finally{RenderGate.Release();}
    }

    private static string PictureId(Guid id,IReadOnlyDictionary<Guid,VideoAsset> videos,IReadOnlyDictionary<Guid,StudioTrack> tracks)
    {
        var path=videos.TryGetValue(id,out var v)?v.Path:tracks[id].Source;
        var sb=new StringBuilder(Path.GetFullPath(path));
        foreach(string f in new[]{path,Path.ChangeExtension(path,".cursor.json"),Path.ChangeExtension(path,".focus.json"),Path.ChangeExtension(path,".keys.json")})
        {
            var info=new FileInfo(f);
            if(info.Exists)sb.Append('|').Append(info.Length).Append('/').Append(info.LastWriteTimeUtc.Ticks);
            else if(f==path)throw new FileNotFoundException("找不到预渲染素材。");
            else sb.Append('|');
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }

    public static RenderSlice[] PlanRender(EditSnapshot edit,IReadOnlyDictionary<Guid,VideoAsset> files,
        IReadOnlyDictionary<Guid,StudioTrack> tracks,int resolution,int fps,ExportCodec codec,CancellationToken token=default)=>
        RenderSlice.Plan(edit,Size(edit,files,resolution),fps,codec==ExportCodec.Hevc,id=>PictureId(id,files,tracks),token);

    public static bool RenderReady(RenderOptions options,RenderSlice part)=>
        File.Exists(Part(options,part))&&File.Exists(Part(options,part)+".sha256");

    private static string Digest(string path)
    {
        using var file=File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(file));
    }

    public static async Task PreRender(EditSnapshot edit,IReadOnlyDictionary<Guid,VideoAsset> files,
        IReadOnlyDictionary<Guid,StudioTrack> tracks,int resolution,int fps,ExportCodec codec,
        RenderOptions options,TimeSpan90 range,IProgress<RenderStatus>? updates,CancellationToken token,bool background=false,Func<bool>? canRender=null)
    {
        if(codec==ExportCodec.Audio)throw new ArgumentException("预渲染需要视频格式。");
        var size=Size(edit,files,resolution);
        var settings=new ExportSettings(resolution,fps,codec);
        var plan=await Task.Run(()=>PlanRender(edit,files,tracks,resolution,fps,codec,token),token);
        if(background)
            await PrepareParts(edit,files,tracks,size,settings,options,plan,range,updates,token,true,canRender);
        else
            await Task.Run(()=>PrepareParts(edit,files,tracks,size,settings,options,plan,range,updates,token,false),token);
    }

    private static async Task<int> PrepareParts(EditSnapshot edit,IReadOnlyDictionary<Guid,VideoAsset> files,
        IReadOnlyDictionary<Guid,StudioTrack> tracks,CaptureSize size,ExportSettings settings,
        RenderOptions options,RenderSlice[] plan,TimeSpan90 range,IProgress<RenderStatus>? updates,
        CancellationToken token,bool background,Func<bool>? canRender=null)
    {
        var pieces=plan.Where(p=>p.Overlaps(range.Start,range.End)).ToArray();
        var keep=pieces.Select(s=>Part(options,s)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        int count=0,reuse=0;
        // A foreground batch runs on a worker. Idle work yields the device
        // completely at each boundary so playback and recording take priority.
        using var batch=!background&&pieces.Length>1?new PictureBatch():null;
        long estimate=RenderSlice.EstimatedBytes(size,settings.Fps,RenderSlice.Span);
        long room=0;
        foreach(var part in pieces)
        {
            token.ThrowIfCancellationRequested();
            while(background&&(RecordingActive||canRender?.Invoke()==false))await Task.Delay(1700,token);
            await RenderGate.WaitAsync(token);
            string dest=Part(options,part),temp=dest+"."+Guid.NewGuid().ToString("N")+".partial.mp4";
            try
            {
                bool hit=await Task.Run(()=>
                {
                    var dir=Directory.CreateDirectory(Folder(options));
                    if(dir.Attributes.HasFlag(FileAttributes.ReparsePoint))throw new IOException("缓存路径不可用。");
                    if(RenderReady(options,part) && new FileInfo(dest+".sha256").Length==64 &&
                        File.ReadAllText(dest+".sha256")==Digest(dest))return true;
                    Drop(dest);
                    // Avoid walking a multi-hour cache once per four seconds.
                    if(room<estimate)
                    {
                        long reserve=estimate*Math.Min(pieces.Length-count+1,16);
                        if(!Space(options,reserve,keep)&&!Space(options,reserve=estimate,keep))
                            throw new IOException("预渲染空间不足。请清理缓存或调整上限。");
                        room=reserve;
                    }
                    return false;
                },token);
                if(hit)reuse++;
                else
                {
                    if(!await DirectExport(edit,files,tracks,size,settings,temp,null,null,token,part,batch))
                        throw new NotSupportedException("当前设备或素材不能直接预渲染，可用常规导出。");
                    await Task.Run(()=>
                    {
                        using(var reader=Mp4PacketSource.OpenCache(temp,size))CheckBlock(reader,part,settings);
                        room-=new FileInfo(temp).Length;
                        var hash=Digest(temp);
                        token.ThrowIfCancellationRequested();
                        File.WriteAllText(temp+".sha256",hash,Encoding.ASCII);
                        File.Move(temp,dest);
                        File.Move(temp+".sha256",dest+".sha256",true);
                    },token);
                }
            }
            finally{Drop(temp);RenderGate.Release();}
            updates?.Report(new(++count,pieces.Length,reuse,new(part.Start,part.End)));
            if(background&&!RenderReady(options,part))break;
            if(background&&!token.IsCancellationRequested&&count>reuse)await Task.Delay(160,token);
        }
        return reuse;
    }

    private static void CheckBlock(Mp4PacketSource reader,RenderSlice part,ExportSettings settings)
    {
        var table=reader.Table;
        if(table.Hevc!=(settings.Codec==ExportCodec.Hevc)||table.SampleCount!=part.Frames||!table.IsSync(0)||
           Math.Abs(table.DurationTicks-EditSession.Time(part.Frames*90000/settings.Fps).Ticks)>1000)
            throw new InvalidDataException("预渲染画面时序不兼容。");
    }

    private sealed class ProgressSink<T>(Action<T> send):IProgress<T>
    {
        public void Report(T value)=>send(value);
    }

    private static async Task<bool> ExportPrepared(EditSnapshot edit,IReadOnlyDictionary<Guid,VideoAsset> files,
        IReadOnlyDictionary<Guid,StudioTrack>? tracks,CaptureSize size,ExportSettings settings,string tmp,
        IProgress<double>? progress,IProgress<string>? status,CancellationToken token,RenderOptions options)
    {
        tracks??=new Dictionary<Guid,StudioTrack>();
        try
        {
            var plan=await Task.Run(()=>PlanRender(edit,files,tracks,settings.Resolution,settings.Fps,settings.Codec,token),token);
            var report=new ProgressSink<RenderStatus>(p=>{
                status?.Report($"分段合成 {p.Ready}/{p.Total} · 复用 {p.Reused} 段");
                progress?.Report(84d*p.Ready/p.Total);
            });
            // If the full set will not fit, go straight to a single-pass
            // export. Existing complete blocks remain valid for range review.
            int reused=await Task.Run(async ()=>
            {
                long missing=0,existing=0;
                foreach(var part in plan)
                {
                    token.ThrowIfCancellationRequested();
                    if(RenderReady(options,part))existing+=new FileInfo(Part(options,part)).Length;
                    else missing+=part.End-part.Start;
                }
                long expected=RenderSlice.EstimatedBytes(size,settings.Fps,missing);
                if(missing>0&&(!RenderSlice.WithinQuota(size,settings.Fps,missing,options.LimitGiB)||
                    expected+existing>((long)Math.Clamp(options.LimitGiB,1,64)<<30)||
                    new DriveInfo(Path.GetPathRoot(RenderRoot)!).AvailableFreeSpace<expected+(2L<<30)))return -1;
                return await PrepareParts(edit,files,tracks,size,settings,options,plan,new(0,edit.Duration),report,token,false);
            },token);
            if(reused<0)return false;
            string? sounds=await InteractionAudio.Soundtrack(edit,files,token);
            var audio=ExportMixer.Prepare(edit,files,tracks,sounds);
            status?.Report($"封装 · 复用 {reused}/{plan.Length} 段");
            await RenderGate.WaitAsync(token);
            try
            {
                await Task.Run(()=>
                {
                    if(!plan.SequenceEqual(PlanRender(edit,files,tracks,settings.Resolution,settings.Fps,settings.Codec,token)))
                        throw new IOException("素材已变化。");
                    MuxBlocks(plan,options,size,settings,audio,tmp,progress,token);
                },token);
            }
            finally{RenderGate.Release();}
            var file=await global::Windows.Storage.StorageFile.GetFileFromPathAsync(tmp);
            var info=await file.Properties.GetVideoPropertiesAsync();
            if(info.Width!=size.Width || info.Height!=size.Height ||
                Math.Abs((info.Duration-EditSession.Time(edit.Duration)).TotalSeconds)>Math.Max(.05,1.5/settings.Fps))
                throw new InvalidDataException("分段时长不符。");
            progress?.Report(100);
            return true;
        }
        catch(Exception ex)when(ex is not (OutOfMemoryException or OperationCanceledException)&&!token.IsCancellationRequested)
        {
            ExportTrace?.Invoke("Render cache fallback "+ex);
            if(File.Exists(tmp))File.Delete(tmp);
            status?.Report("正在使用常规合成");
            return false;
        }
    }

    public static async Task<string> ReviewRender(EditSnapshot edit,IReadOnlyDictionary<Guid,VideoAsset> files,
        IReadOnlyDictionary<Guid,StudioTrack> tracks,int resolution,int fps,ExportCodec codec,RenderOptions options,
        RenderSlice[] parts,CancellationToken token)
    {
        if(parts.Length==0)throw new InvalidOperationException("还没有准备好的画面。");
        var sounds=await InteractionAudio.Soundtrack(edit,files,token);
        long a=ExportGrid.AudioAt(parts[0].Start),b=ExportGrid.AudioAt(parts[^1].End);
        var audio=ExportMixer.Prepare(edit,files,tracks,sounds).Where(s=>s.End>a&&s.Begin<b)
            .Select(s=>s with{Begin=Math.Max(a,s.Begin)-a,End=Math.Min(b,s.End)-a,Offset=s.Offset+Math.Max(0,a-s.Begin)}).ToArray();
        string path=Path.Combine(Path.GetTempPath(),$"BaiCut-review-{Guid.NewGuid():N}.mp4");
        var size=Size(edit,files,resolution);
        await RenderGate.WaitAsync(token);
        try
        {
            await Task.Run(()=>
            {
                var plan=PlanRender(edit,files,tracks,resolution,fps,codec,token);
                int index=Array.IndexOf(plan,parts[0]);
                if(index<0||index+parts.Length>plan.Length||!plan.AsSpan(index,parts.Length).SequenceEqual(parts))
                    throw new InvalidDataException("请重新准备选中范围。");
                foreach(var slice in parts)
                {
                    token.ThrowIfCancellationRequested();
                    var stored=Part(options,slice);
                    if(!RenderReady(options,slice)||new FileInfo(stored+".sha256").Length!=64||
                        File.ReadAllText(stored+".sha256")!=Digest(stored))
                        throw new InvalidDataException("这段画面需要重新准备。");
                }
                MuxBlocks(parts,options,size,new(resolution,fps,codec),audio,path,null,token);
            },token);
            return path;
        }
        catch{if(File.Exists(path))File.Delete(path);throw;}
        finally{RenderGate.Release();}
    }

    // Retime independently encoded closed GOPs onto one absolute frame grid.
    // Mix/audio-encode once, including spans straddling an encoder boundary.
    private static void MuxBlocks(RenderSlice[] parts,RenderOptions options,CaptureSize size,ExportSettings settings,
        ExportMixer.SpanInfo[] audio,string tmp,IProgress<double>? progress,CancellationToken token)
    {
        MFStartup().CheckError();
        try
        {
            using var input=MFCreateSourceReaderFromURL(Part(options,parts[0]),null);
            using var native=input.GetNativeMediaType(SourceReaderIndex.FirstVideoStream,0);
            using var file=MFCreateFile(FileAccessMode.MfAccessModeReadwrite,FileOpenMode.MfOpenModeFailIfExist,FileFlags.None,tmp);
            using var writer=MFCreateSinkWriterFromURL(tmp,file,null);
            int video=writer.AddStream(native);
            writer.SetInputMediaType(video,native,null);
            int sound=audio.Length!=0?SessionAudio.AddStream(writer,true):-1;
            using var mixer=new ExportMixer(audio,token);
            Action<IMFSample> emit=s=>writer.WriteSample(sound,s);
            writer.BeginWriting();
            byte[]? header=null;
            var grid=new ExportGrid(parts[^1].End-parts[0].Start,settings.Fps);
            long index=0;
            foreach(var part in parts)
            {
                using var packets=Mp4PacketSource.OpenCache(Part(options,part),size);
                CheckBlock(packets,part,settings);
                header??=packets.Table.Header.ToArray();
                if(!packets.Table.Header.SequenceEqual(header))throw new InvalidDataException("视频编码参数不一致。");
                for(int i=0;i<packets.Table.SampleCount;i++)
                {
                    token.ThrowIfCancellationRequested();
                    bool key=packets.Table.IsSync(i);
                    var data=packets.MuxPacket(i,key);
                    using var block=MFCreateMemoryBuffer(data.Count);
                    block.Lock(out var dest,out _,out _);
                    try{Marshal.Copy(data.Array!,data.Offset,dest,data.Count);}
                    finally{block.Unlock();}
                    block.CurrentLength=data.Count;
                    using var sample=MFCreateSample();
                    sample.AddBuffer(block);
                    var frame=grid.At(index++);
                    sample.SampleTime=EditSession.Time(frame.Start).Ticks;
                    sample.SampleDuration=EditSession.Time(frame.End).Ticks-sample.SampleTime;
                    if(key)sample.Set(SampleAttributeKeys.CleanPoint,1u).CheckError();
                    writer.WriteSample(video,sample);
                    if(sound>=0)mixer.Through(frame.End,emit,token);
                }
                progress?.Report(84+15d*index/grid.Frames);
            }
            if(index!=grid.Frames)throw new InvalidDataException("缓存不完整。");
            writer.Finalize();
        }
        finally{MFShutdown().CheckError();}
    }
}

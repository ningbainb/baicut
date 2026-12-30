using System.Runtime.CompilerServices;
using BaiCut.Core;

namespace BaiCut.Media.Windows;

public static partial class EditorMedia
{
    // Reuse only a successful export of the same immutable revision. The previous
    // deliverable stays independent. No extra copy of a recording is held in a cache.
    private static readonly ConditionalWeakTable<EditSnapshot,ExportReceipt> ExportReceipts = new();
    private sealed class ExportReceipt { public CompletedExport? Last; }
    private readonly record struct ExportSettings(int Resolution,int Fps,ExportCodec Codec);

    private sealed record FileVersion(string Path,long Bytes,long Changed)
    {
        public static FileVersion? Read(string path)
        {
            try
            {
                var f = new FileInfo(path);
                return f.Exists && !f.Attributes.HasFlag(FileAttributes.ReparsePoint) ?
                    new(f.FullName,f.Length,f.LastWriteTimeUtc.Ticks) : null;
            }
            catch (Exception ex) when(ex is IOException or UnauthorizedAccessException) { return null; }
        }
    }

    private sealed record Input(Guid Id,bool Layer,WeakReference<object> Source,FileVersion File);

    private static Input[]? CaptureInputs(EditSnapshot edit,IReadOnlyDictionary<Guid,VideoAsset> assets,
        IReadOnlyDictionary<Guid,StudioTrack>? tracks)
    {
        var inputs=new List<Input>();
        foreach (var id in edit.Clips.Select(c=>c.SourceId).Distinct())
        {
            var source=assets[id];
            if (FileVersion.Read(source.Path) is not { } version) return null;
            inputs.Add(new(id,false,new(source),version));
        }
        foreach(var id in edit.Layers.Where(l=>l.Card==null).Select(l=>l.MediaId).Distinct())
        {
            if (tracks==null || !tracks.TryGetValue(id,out var t) || FileVersion.Read(t.Source) is not { } version) return null;
            inputs.Add(new(id,true,new(t),version));
        }
        return inputs.ToArray();
    }

    private sealed record CompletedExport(ExportSettings Format, Input[] Inputs, FileVersion Output)
    {
        public CompletedExport WithOutput(string file) => FileVersion.Read(file) is { } version ? this with { Output=version } : this;
        public bool Matches(ExportSettings request,IReadOnlyDictionary<Guid,VideoAsset> assets,IReadOnlyDictionary<Guid,StudioTrack>? tracks)
        {
            if (Format!=request || Output!=FileVersion.Read(Output.Path)) return false;
            foreach (var input in Inputs)
            {
                object? current=input.Layer ? tracks?.GetValueOrDefault(input.Id) : assets.GetValueOrDefault(input.Id);
                if(!input.Source.TryGetTarget(out var original) || !ReferenceEquals(original,current) ||
                    FileVersion.Read(input.File.Path)!=input.File) return false;
            }
            return true;
        }

        public async Task<bool> CopyToAsync(string tmp,IProgress<double>? progress,CancellationToken token)
        {
            bool keep=false,created=false;
            try
            {
                await using var source = new FileStream(Output.Path,FileMode.Open,FileAccess.Read,FileShare.Read,
                    1,FileOptions.Asynchronous|FileOptions.SequentialScan);
                if (Output!=FileVersion.Read(Output.Path)) return false;
                await using var dest=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.Asynchronous);
                created=true;
                byte[] buffer=new byte[1024*1024];
                int bytes,percent=0;
                while((bytes=await source.ReadAsync(buffer,token).ConfigureAwait(false))!=0)
                {
                    await dest.WriteAsync(buffer.AsMemory(0,bytes),token).ConfigureAwait(false);
                    int next=(int)(100d*dest.Position/Output.Bytes);
                    if (next>percent) { percent=next; progress?.Report(next); }
                }
                keep=dest.Length==Output.Bytes && Output==FileVersion.Read(Output.Path);
                return keep;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            finally { if(created && !keep) File.Delete(tmp); }
        }
    }

    private static string Publish(string tmp,string directory,string title,string extension)
    {
        for (int n=1; n<=999; n++)
        {
            var file=Path.Combine(directory,title+(n==1 ? "" : $" ({n})")+extension);
            try { File.Move(tmp,file,false); return file; }
            catch (IOException) when (File.Exists(file)) { }
        }
        throw new IOException("目录下已有过多同名文件，请换一个名称。");
    }
}

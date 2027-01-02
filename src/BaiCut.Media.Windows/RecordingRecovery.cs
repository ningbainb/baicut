using System.Text.RegularExpressions;
using Windows.Media.Editing;
using Windows.Storage;

namespace BaiCut.Media.Windows;

// User initiated, only BaiCut's per-take partial MP4/MOV files in the chosen folder.
// Never rename a source, follow a reparse point, or claim a file still in use.
public static partial class RecordingRecovery
{
    [GeneratedRegex(@"^\.BaiCut (?<stamp>[0-9]{4}-[0-9]{2}-[0-9]{2} [0-9]{2}-[0-9]{2}-[0-9]{2})-(?<id>[a-f0-9]{32})\.partial\.(?:mp4|mov)$",RegexOptions.CultureInvariant)]
    private static partial Regex PartialFile();

    public static async Task<string?> LatestAsync(string folder,CancellationToken token)
    {
        var directory=new DirectoryInfo(Path.GetFullPath(folder));
        if(!directory.Exists)return null;
        var candidates=directory.EnumerateFiles(".BaiCut *.partial.*",SearchOption.TopDirectoryOnly)
            .Where(f=>PartialFile().IsMatch(f.Name) && !f.Attributes.HasFlag(System.IO.FileAttributes.ReparsePoint) && f.Length>128)
            .OrderByDescending(f=>f.LastWriteTimeUtc).Take(16);
        foreach(var item in candidates)
        {
            token.ThrowIfCancellationRequested();
            var key=PartialFile().Match(item.Name);
            string name="BaiCut 找回 "+key.Groups["stamp"].Value+" "+key.Groups["id"].Value[..8]+item.Extension;
            string target=Path.Combine(directory.FullName,name);
            if(File.Exists(target))continue;
            FileStream input;
            try {input=new FileStream(item.FullName,FileMode.Open,FileAccess.Read,FileShare.Read,65536,true);}
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){continue;}
            using(input)
            {
                try
                {
                    ProductionCapture.PrepareReader(item.FullName);
                    var clip=await MediaClip.CreateFromFileAsync(await StorageFile.GetFileFromPathAsync(item.FullName));
                    var props=clip.GetVideoEncodingProperties();
                    if(clip.OriginalDuration.Ticks<=0 || props.Width==0 || props.Height==0)continue;
                    var check=new MediaComposition();
                    check.Clips.Add(clip);
                    using var still=await check.GetThumbnailAsync(TimeSpan.Zero,160,90,VideoFramePrecision.NearestFrame);
                    if(still.Size==0)continue;
                }
                catch(Exception ex) when(ex is not OperationCanceledException){continue;}
                string temp=Path.Combine(directory.FullName,".BaiCut-restore-"+Guid.NewGuid().ToString("N")+".tmp");
                bool created=false;
                try
                {
                    using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true))
                    {
                        created=true;
                        await input.CopyToAsync(output,token);
                        if(output.Length!=input.Length)throw new IOException("恢复副本长度不一致。");
                        output.Flush(true);
                    }
                    token.ThrowIfCancellationRequested();
                    File.Move(temp,target,false);
                    created=false;
                    return target;
                }
                finally {if(created)File.Delete(temp);}
            }
        }
        return null;
    }
}

using System.Text.Json;
using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private ProjectFile DescribeProject(string folder,int floor = 1)
    {
        var edit = Edit;
        var tracked = edit.Clips.Where(c => c.Pointer != null).Select(c => c.SourceId).ToHashSet();
        var insetPointers=edit.Layers.Where(l=>l.MainStyle?.Pointer!=null)
            .Select(l=>_tracks[l.MediaId].Source).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach(var asset in _assets.Values)if(insetPointers.Contains(asset.Path))tracked.Add(asset.Id);
        var assets = _assets.Values.Select(a => new FileRef(a.Id,Path.GetRelativePath(folder,a.Path),a.Duration,
            tracked.Contains(a.Id) && a.Pointer?.HasPath == true){TitleCanvas=a.TitleCanvas}).ToArray();
        var layers = edit.Layers.Select(l => new LayerReference(l.Card == null ?
            Path.GetRelativePath(folder,_tracks[l.MediaId].Source) : "",l)).ToArray();
        var bin = _importedMedia.Where(_tracks.ContainsKey).Select(id =>
            new LibraryItem(id,Path.GetRelativePath(folder,_tracks[id].Source),_tracks[id].Kind)).ToArray();
        int schema = edit.Layers.Any(l=>l.KeepTime) ? 18 : assets.Any(a=>a.TitleCanvas!=null)||edit.Look.Aspect>4 || _projectSetup!=null || edit.Sounds.Adaptive || edit.Clips.Any(c=>c.Rotation!=null||c.Layout!=null||c.Textures!=null||c.Inset?.Portrait?.Moves!=null) ||
            edit.Layers.Any(l=>l.Rotation!=null||l.Card?.Art!=null||l.Portrait?.Moves!=null||l.MainStyle?.Layout!=null||l.MainStyle?.Textures!=null)||edit.Sounds.Typing!=TypingVoice.Off ||
            edit.Keys.EnglishTyping||edit.Keys.Edits?.Any(k=>k.Hidden||k.Muted||k.Activity==KeyboardActivity.Typing)==true ? 17 : edit.Clips.Any(c=>c.Inset?.Portrait is {Background:not PortraitBackground.Original}) ||
            edit.Layers.Any(l=>l.Portrait is {Background:not PortraitBackground.Original}) ? 16 :
            edit.Clips.Any(c=>c.Inset?.Portrait!=null || c.Pointer?.Glide==true) ||
            edit.Layers.Any(l=>l.Portrait!=null || l.MainStyle?.Pointer?.Glide==true) ? 15 :
            edit.Clips.Any(c=>c.Inset!=null) || edit.Layers.Any(l=>l.MainStyle!=null) ? 14 :
            edit.Clips.Any(c=>c.Spatial?.Any(s=>s.Opening!=null)==true) ? 13 : edit.Clips.Any(c=>c.NeedsSchema12) || edit.Layers.Any(l=>l.Animation!=null) ? 12 : edit.Clips.Any(c => c.NeedsSchema11) ? 11 : edit.Clips.Any(c => c.Spatial != null) ? 10 : edit.Look.Finish != null || edit.Clips.Any(c => c.Finish != null) ? 9 :
            edit.Keys.Edits != null || edit.Layers.Any(l=>l.Framing!=null) ? 8 : bin.Length>0 ? 7 : tracked.Count != 0 ? 6 : edit.Layers.Any(l => l.Card != null) ? 5 :
            edit.Dialogue.Cues.Count > 0 || edit.Dialogue.Style != new SubtitleLook() || !edit.Dialogue.Visible ? 4 :
            layers.Length > 0 || edit.Look.Decorated ? 3 : edit.Clips.Any(c => c.Caption != null) ? 2 : 1;
        return new(Math.Max(schema,floor),_name,assets,edit.Clips.ToArray(),edit.Look,_marks.ToArray(),_position,
            _session!.Selected,layers,edit.Dialogue.Cues.ToArray(),edit.Dialogue.Style,edit.Dialogue.Visible,edit.Sounds,edit.Keys,bin.Length>0 ? bin : null){Setup=_projectSetup is {} setup?setup with{Aspect=edit.Look.Aspect,Width=edit.Look.RatioWidth,Height=edit.Look.RatioHeight}:null};
    }

    private static byte[] EncodeProject(ProjectFile file)
    {
        if (file.Assets.Length > 512 || file.Clips.Length > 10000 || file.Marks.Length > 20000 ||
            file.Layers is { Length: > 2048 } || file.Layers?.Select(l=>l.Layer.MediaId).Distinct().Count() > 120)
            throw new InvalidDataException(Ui("该工程超过可重开规模，请分成多个工程。"));
        var bytes=JsonSerializer.SerializeToUtf8Bytes(StorePictures(file),JsonSerializerOptions.Web);
        if (bytes.Length > MaxManifestBytes) throw new InvalidDataException(Ui("工程清单超过 32 MB。请减少标题中的内嵌图片，或使用独立图片轨道。"));
        return bytes;
    }

    private async Task CollectProjectDialog()
    {
        if (!Ready || _dialog || _exportCancel != null) return;
        PausePlayback();
        _dialog = true;
        try
        {
            var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.VideosLibrary };
            picker.FileTypeFilter.Add("*");
            WinRT.Interop.InitializeWithWindow.Initialize(picker,_hwnd);
            var folder = await picker.PickSingleFolderAsync();
            if (folder == null || !Ready) return;
            var status = Copy(Ui("准备复制视频、声音和轨迹…"),13);
            var bar = new ProgressBar { Minimum=0,Maximum=1,Height=6 };
            var body = Rail(12,true);
            body.Children.Add(status); body.Children.Add(bar);
            var dialog = new ContentDialog { Title=Ui("整理工程与素材"), Content=body, XamlRoot=_root.XamlRoot, CloseButtonText=Ui("取消") };
            _exportCancel = new CancellationTokenSource();
            var cancel = _exportCancel;
            dialog.CloseButtonClick += (_,_) => cancel.Cancel();
            var show = dialog.ShowAsync();
            string output;
            try
            {
                output = await CollectProjectAsync(folder.Path,
                    new Progress<double>(v => { bar.Value=v; status.Text=UiF($"复制工程文件    {v:P0}"); }),cancel.Token);
            }
            finally { dialog.Hide(); await show; }
            Notify(Ui("已整理到 ") + Path.GetFileName(Path.GetDirectoryName(output)) + Ui("。原工程未变。"));
        }
        catch (OperationCanceledException) { Notify(Ui("已取消整理，原工程未变。")); }
        catch (Exception ex) { Notify(Ui("整理失败。") + ex.Message); }
        finally { _exportCancel?.Dispose(); _exportCancel = null; _dialog=false; }
    }

    private Task<string> CollectProjectAsync(string parent,IProgress<double>? progress,CancellationToken token)
    {
        return CopyProject(DescribeProject(parent),parent,progress,token);
    }

    private static Task<string> CopyProject(ProjectFile file,string parent,IProgress<double>? progress,CancellationToken token,
        Dictionary<Guid,PointerRecording>? importedPointers = null, string? report = null,Dictionary<Guid,KeyboardEvent[]>? importedKeys=null)
    {
        // Snapshot before leaving the dispatcher. Resolve all paths from this immutable copy.
        return Task.Run(async () =>
        {
            var sources = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string Add(string input,string group)
            {
                var full=Path.GetFullPath(input,parent);
                if (sources.TryGetValue(full,out var known)) return known;
                string leaf=Path.GetFileName(full);
                string candidate=Path.Combine(group,leaf);
                for(int n=2;!names.Add(candidate);n++)
                    candidate=Path.Combine(group,$"{Path.GetFileNameWithoutExtension(leaf)}-{n}{Path.GetExtension(leaf)}");
                sources.Add(full,candidate);
                return candidate;
            }
            var assets = new List<FileRef>();
            foreach (var item in file.Assets)
            {
                string source=Path.GetFullPath(item.Path,parent);
                string destination=Add(source,"素材/画面");
                assets.Add(item with { Path=destination });
                if(importedPointers != null) continue;
                foreach (string ext in new[]{".cursor.json",".focus.json",".keys.json",".markers.txt",".mic.m4a",".system.m4a"})
                {
                    string sidecar=Path.ChangeExtension(source,ext);
                    if (!File.Exists(sidecar))
                    {
                        if (ext==".cursor.json" && item.WithCursor) throw new FileNotFoundException(Ui("缺少必要的指针轨迹。"));
                        continue;
                    }
                    string relative=Path.ChangeExtension(destination,ext);
                    if (sources.TryGetValue(sidecar,out var prior) && prior == relative) continue;
                    if (!names.Add(relative)) throw new IOException(Ui("关联文件名重复。请先区分同名原片。"));
                    sources.Add(sidecar,relative);
                }
            }
            var layers = (file.Layers ?? []).Select(l => l.Layer.Card != null ? l :
                l with { Path=Add(l.Path,l.Layer.AudioOnly ? "素材/声音" : "素材/叠加") }).ToArray();
            var bin=file.Library?.Select(item=>item with {Path=Add(item.Path,"素材/素材库")}).ToArray();
            var bytes=EncodeProject(file with { Assets=assets.ToArray(), Layers=layers, Library=bin });
            long total=sources.Keys.Sum(s=>new FileInfo(s).Length), done=0;
            var title=SafeName(file.Name);
            return await PublishProject(parent,title,async stage=>
            {
                var buffer=new byte[1024*1024];
                double sent=-1;
                foreach (var (source,destination) in sources)
                {
                    token.ThrowIfCancellationRequested();
                    string target=Path.Combine(stage,destination);
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    await using var input=new FileStream(source,FileMode.Open,FileAccess.Read,FileShare.Read,1,FileOptions.Asynchronous|FileOptions.SequentialScan);
                    await using var output=new FileStream(target,FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.Asynchronous);
                    int count;
                    while((count=await input.ReadAsync(buffer,token))>0)
                    {
                        await output.WriteAsync(buffer.AsMemory(0,count),token);
                        done+=count;
                        double value=(double)done/Math.Max(1,total);
                        if (value-sent>=.01) { progress?.Report(value); sent=value; }
                    }
                    if (output.Length!=input.Length) throw new IOException(Ui("素材复制不完整。"));
                }
                if(importedPointers != null)
                {
                    foreach(var a in assets)
                    {
                        if(importedKeys!=null&&importedKeys.TryGetValue(a.Id,out var inputEvents)&&inputEvents.Length>0)
                        {
                            var keyFile=Path.ChangeExtension(Path.Combine(stage,a.Path),".keys.json");
                            if(!File.Exists(keyFile))
                            {
                                await using var keys=new FileStream(keyFile,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true);
                                await JsonSerializer.SerializeAsync(keys,inputEvents,JsonSerializerOptions.Web,token);
                            }
                        }
                        if(!importedPointers.TryGetValue(a.Id,out var pointer)) continue;
                        string cursor=Path.ChangeExtension(Path.Combine(stage,a.Path),".cursor.json");
                        if(File.Exists(cursor)) continue;
                        await using var stream=new FileStream(cursor,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true);
                        await JsonSerializer.SerializeAsync(stream,pointer,JsonSerializerOptions.Web,token);
                    }
                    if (report != null) await File.WriteAllTextAsync(Path.Combine(stage,"迁移说明.txt"),report,token);
                }
                return bytes;
            },token);
        },token);
    }

    private static async Task<string> PublishProject(string parent,string title,
        Func<string,Task<byte[]>> populate,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if(!Path.IsPathFullyQualified(parent))throw new IOException(Ui("请在电脑上选择存放项目的文件夹。"));
        string stage=Path.Combine(parent,".baicut-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        bool published=false;
        try
        {
            var bytes=await populate(stage);
            token.ThrowIfCancellationRequested();
            const string manifest="打开工程.baicut.json";
            await File.WriteAllBytesAsync(Path.Combine(stage,manifest),bytes,token);
            token.ThrowIfCancellationRequested();
            string name=Path.Combine(parent,title+" - BaiCut");
            string final=name;
            for(int n=2;Directory.Exists(final) || File.Exists(final);n++) final=name+" "+n;
            Directory.Move(stage,final);
            published=true;
            return Path.Combine(final,manifest);
        }
        finally
        {
            if(!published && Directory.Exists(stage))
            {
                // Only remove the temporary directory created by this invocation, never the selected destination.
                var info=new DirectoryInfo(stage);
                if (info.Parent?.FullName==Path.TrimEndingDirectorySeparator(Path.GetFullPath(parent)) &&
                    !info.Attributes.HasFlag(FileAttributes.ReparsePoint) && info.Name.StartsWith(".baicut-",StringComparison.Ordinal))
                    try { info.Delete(true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
    }
}

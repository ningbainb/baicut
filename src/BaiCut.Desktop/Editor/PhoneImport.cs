using BaiCut.Core;
using BaiCut.Media.Windows;
using Windows.Storage;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    // A phone or shell provider can return a StorageFile with no usable path.
    // Keep the picker grant and let Windows transfer just the selected objects.
    private static bool NeedsLocalCopy(StorageFile file) =>
        !Path.IsPathFullyQualified(file.Path) || file.Path.StartsWith(@"\\?\",StringComparison.Ordinal);

    private static Task<(string Manifest,long Length,string First)> CopyPhoneProject(string title,
        IReadOnlyList<StorageFile> selection,string parent,IProgress<double>? progress,CancellationToken token)
    {
        StorageFile[] files=[..selection];
        if(files.Length is <1 or >512)throw new InvalidDataException(Ui("请选择 1 至 512 个视频。"));
        return Task.Run(async ()=>
        {
            var assets=new List<FileRef>(files.Length);
            var clips=new List<EditClip>(files.Length);
            string manifest=await PublishProject(parent,SafeName(title),async stage=>
            {
                var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var folder=Directory.CreateDirectory(Path.Combine(stage,Ui("素材"),Ui("画面")));
                var dest=await StorageFolder.GetFolderFromPathAsync(folder.FullName).AsTask(token);
                foreach(var file in files)
                {
                    token.ThrowIfCancellationRequested();
                    var leaf=PhoneInput.VideoLeaf(file.Name,names);
                    var before=await file.GetBasicPropertiesAsync().AsTask(token);
                    var copy=await file.CopyAsync(dest,leaf,NameCollisionOption.FailIfExists).AsTask(token);
                    token.ThrowIfCancellationRequested();
                    var size=new FileInfo(copy.Path).Length;
                    if(size<=0 || before.Size>0 && (ulong)size!=before.Size)
                        throw new IOException(UiF($"「{leaf}」复制不完整，请检查手机连接。"));
                    var asset=await VideoAsset.Load(copy.Path);
                    assets.Add(new(asset.Id,Path.GetRelativePath(stage,copy.Path),asset.Duration));
                    clips.Add(new(Guid.NewGuid(),asset.Id,0,asset.Duration));
                    progress?.Report((double)clips.Count/files.Length);
                }
                return EncodeProject(new ProjectFile(6,title,[..assets],[..clips],default,[],0,0));
            },token);
            return (manifest,clips.Sum(c=>c.Length),Path.Combine(Path.GetDirectoryName(manifest)!,assets[0].Path));
        },token);
    }
}

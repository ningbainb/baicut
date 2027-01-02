using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics.Imaging;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;

namespace BaiCut.Desktop;

internal sealed record PersonalTitle(Guid Id,TitleEntry Info);

internal static class TitleLibrary
{
    private static string Home=>Path.Combine(AppStorage.Home,"Titles");
    private static string FileOf(Guid id)=>Path.Combine(Home,id.ToString("N")+".dogsctitle");
    private static readonly Lock Gate=new();
    public static IReadOnlyList<PersonalTitle> Entries()
    {
        var entries=new List<PersonalTitle>();
        if(!Directory.Exists(Home))return entries;
        var header=new byte[4096];
        foreach(var file in new DirectoryInfo(Home).EnumerateFiles("*.dogsctitle").OrderByDescending(f=>f.LastWriteTimeUtc).Take(512))
        {
            if(!Guid.TryParseExact(Path.GetFileNameWithoutExtension(file.Name),"N",out var id)||
               file.Attributes.HasFlag(FileAttributes.ReparsePoint)||file.Length>TitlePackage.MaxFile)continue;
            try
            {
                using var fs=file.OpenRead();
                int n=fs.ReadAtLeast(header,4096,throwOnEndOfStream:false);
                entries.Add(new(id,TitlePackage.ReadIndex(header.AsSpan(0,n))));
            }
            catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or InvalidDataException){ }
        }
        return entries;
    }

    internal static byte[] Bounded(string path,int limit)
    {
        var f=new FileInfo(path);
        if(!f.Exists||f.FullName.StartsWith(@"\\",StringComparison.Ordinal)||f.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidDataException(Ui("请选择本地常规文件。"));
        using var input=f.OpenRead();
        if(input.Length<=0||input.Length>limit)throw new InvalidDataException(UiF($"单个文件不能超过 {limit/1048576} MB。"));
        var bytes=new byte[(int)input.Length];input.ReadExactly(bytes);return bytes;
    }

    public static TitlePackage Read(Guid id)=>TitlePackage.Decode(Bounded(FileOf(id),TitlePackage.MaxFile));

    public static Guid Save(TitlePackage book)=>SaveData(book.Encode());

    public static Guid SaveData(byte[] bytes)
    {
        TitlePackage.Decode(bytes);
        var info=TitlePackage.ReadIndex(bytes);
        lock(Gate)
        {
            Directory.CreateDirectory(Home);
            var all=Entries();
            if(all.FirstOrDefault(e=>e.Info.Digest==info.Digest) is {} same)return same.Id;
            if(all.Count>=512)throw new InvalidDataException(Ui("请先整理模板库，最多保存 512 项。"));
            Guid id=Guid.NewGuid();
            string path=FileOf(id),temp=path+".tmp";
            try
            {
                using(var output=File.Open(temp,FileMode.CreateNew,FileAccess.Write))output.Write(bytes);
                File.Move(temp,path);return id;
            }
            finally{if(File.Exists(temp))File.Delete(temp);}
        }
    }

    public static void Archive(Guid id)
    {
        lock(Gate)
        {
            var folder=Directory.CreateDirectory(Path.Combine(Home,"Archive")).FullName;
            File.Move(FileOf(id),Path.Combine(folder,Path.GetFileName(FileOf(id))));
        }
    }

    public static async Task<string> Image(string path)
    {
        byte[] original=await Task.Run(()=>Bounded(path,16*1024*1024));
        using var stream=new InMemoryRandomAccessStream();
        await stream.AsStreamForWrite().WriteAsync(original);stream.Seek(0);
        var image=await BitmapDecoder.CreateAsync(stream);
        if(image.PixelWidth==0||image.PixelHeight==0||(long)image.PixelWidth*image.PixelHeight>32000000)
            throw new InvalidDataException(Ui("请使用 3200 万像素以内的图片。"));
        for(int max=1440;max>=360;max/=2)
        {
            double scale=Math.Min(1,max/(double)Math.Max(image.PixelHeight,image.PixelWidth));
            uint w=Math.Max(1,(uint)Math.Round(image.PixelWidth*scale)),h=Math.Max(1,(uint)Math.Round(image.PixelHeight*scale));
            var pixels=await image.GetPixelDataAsync(BitmapPixelFormat.Bgra8,BitmapAlphaMode.Straight,
                new BitmapTransform{ScaledWidth=w,ScaledHeight=h},ExifOrientationMode.IgnoreExifOrientation,ColorManagementMode.ColorManageToSRgb);
            using var output=new InMemoryRandomAccessStream();
            var encoder=await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId,output);
            encoder.SetPixelData(BitmapPixelFormat.Bgra8,BitmapAlphaMode.Straight,w,h,96,96,pixels.DetachPixelData());
            await encoder.FlushAsync();
            if(output.Size>1048576)continue;
            output.Seek(0);byte[] data=new byte[(int)output.Size];await output.AsStreamForRead().ReadExactlyAsync(data);
            return Convert.ToBase64String(data);
        }
        throw new InvalidDataException(Ui("图片压缩后仍然超过 1 MB。"));
    }

    // macOS has no equivalent for some of the native vectors. Ship a PNG
    // fallback while keeping the original editable vector in BaiCut's field.
    public static byte[] Exchange(TitlePackage book)=>book.Encode(n=>
    {
        var frame=TitlePixels.Render(n,800,800);
        return AsPng(frame).GetAwaiter().GetResult();
    });
    private static async Task<byte[]> AsPng(CaptionFrame frame)
    {
        using var stream=new InMemoryRandomAccessStream();
        var encoder=await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId,stream);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8,BitmapAlphaMode.Premultiplied,(uint)frame.Box.Width,(uint)frame.Box.Height,96,96,frame.Bgra);
        await encoder.FlushAsync();stream.Seek(0);
        byte[] data=new byte[(int)stream.Size];await stream.AsStreamForRead().ReadExactlyAsync(data);return data;
    }
}

internal sealed partial class EditorWindow
{
    private async Task PlaceTitle(TitlePackage book,bool insert,long? where=null,(int X,int Y)? point=null)
    {
        if(!Ready||_dialog){Notify(Ui("请先添加主画面。"));return;}
        if(insert&&(_clipLocked||_cueLocked)){Notify(Ui("请先解锁主轨和字幕轨。"));return;}
        _dialog=true;
        var temp=new List<string>();
        try
        {
            PausePlayback();
            var basis=Edit;
            var draft=_session!.Fork();
            long at=Math.Clamp(where??_position,0,insert?basis.Duration:basis.Duration-1);
            VideoAsset? source=null;
            if(book.Parts.Count==1&&point is {} p)book=book with{Parts=[book.Parts[0] with{Left=p.X,Top=p.Y}]};
            if(insert)
            {
                if(_assets.Count>=512)throw new InvalidDataException(Ui("工程视频数量已达上限。"));
                Notify(Ui("正在插入独立标题片段…"));
                var v=_assets[basis.Clips[basis.Find(Math.Min(at,basis.Duration-1))].SourceId];
                source=await BlackClipAsync(_folder,book.Duration,v,_thumbCancel.Token);
                temp.Add(source.Path);
                if(!draft.InsertSource(at,source.Id,source.Duration))throw new InvalidDataException(Ui("无法插入标题底片。"));
            }
            var ids=draft.Place(book,at);
            if(ids.Length==0)throw new InvalidDataException(Ui("无法放置模板。"));
            var tracks=new Dictionary<Guid,StudioTrack>();
            foreach(var sound in book.Samples)
            {
                if(_tracks.Count+tracks.Count>=120||at+sound.Start>=draft.Current.Duration)
                    throw new InvalidDataException(Ui("没有足够的音效轨道或剩余时长。"));
                var path=Path.Combine(ProjectMediaFolder(_folder),"音效-"+Guid.NewGuid().ToString("N")+"."+sound.Extension);
                using(var file=File.Open(path,FileMode.CreateNew,FileAccess.Write))
                {
                    temp.Add(path);await file.WriteAsync(sound.Audio);
                }
                var track=await StudioTrack.Load(path,LayerType.Audio);
                var id=Guid.NewGuid();
                long length=Math.Min(Math.Min(track.Duration-sound.Offset,sound.Length),draft.Current.Duration-at-sound.Start);
                if(length<=0||!draft.SetLayer(new(id,LayerType.Audio,at+sound.Start,length,sound.Offset,sound.Volume)))
                    throw new InvalidDataException(Ui("无法解码模板音效。"));
                tracks[id]=track;
            }
            if(_closed||!_session.CommitDraft(basis,draft))throw new InvalidDataException(Ui("时间线已变化，请重新放置。"));
            temp.Clear();
            if(source!=null)_assets[source.Id]=source;
            foreach(var (id,track) in tracks)_tracks[id]=track;
            ClearGroup();_chosenLayer=ids[0];_hideRight=false;_tab=Inspector.Motion;
            var first=Edit.Layers.First(l=>l.Id==ids[0]);
            var preview=(long)((first.Card?.Art?.Poster??.55)*90000);
            Changed(first.Start+Math.Clamp(preview,0,first.Length-1));
            if(!insert&&book.Duration>Edit.Duration-at)Notify(Ui("已按主画面剩余时长裁短标题。可用「独立插入」保留完整时长。"));
        }
        catch(Exception ex){Notify(ex.Message);}
        finally
        {
            _dialog=false;
            foreach(var path in temp)try{File.Delete(path);}catch(IOException){ }
        }
    }

    private async Task SaveSelection(IReadOnlyList<LayerClip> group)
    {
        if(_dialog||!Ready||group.Count==0)return;
        _dialog=true;PausePlayback();
        try
        {
            if(group.Any(x=>x.Card==null&&x.Kind is not (LayerType.Photo or LayerType.Audio)))
                throw new InvalidDataException(Ui("请选择标题、贴图和音效。"));
            long origin=group.Min(l=>l.Start);
            var parts=new List<TitlePart>();var samples=new List<TitleSample>();
            foreach(var item in group)
            {
                if(item.Card!=null){parts.Add(TitlePart.Capture(item,origin));continue;}
                var track=_tracks[item.MediaId];
                if(item.Kind==LayerType.Audio)
                {
                    if(samples.Count>=16||samples.Sum(x=>x.Audio.Length)>=16*1024*1024)throw new InvalidDataException(Ui("音效总大小不能超过 16 MB。"));
                    var data=await Task.Run(()=>TitleLibrary.Bounded(track.Source,TitlePackage.MaxAudio));
                    samples.Add(new(Path.GetExtension(track.Source).TrimStart('.').ToLowerInvariant(),data,item.Start-origin,item.Length,item.Offset,item.Volume));
                    continue;
                }
                string png=await TitleLibrary.Image(track.Source);
                var picture=new TitleArt("studio",[new(TitleShape.Image,Width:1,Height:1,Entrance:TitleEntrance.Still,Exit:0,Png:png)],
                    Sticker:true,Aspect:track.Width/(double)track.Height).Card(Ui("图片贴图"));
                var box=track.Frame(item,EditorMedia.Size(Edit,_assets,1080));
                var size=EditorMedia.Size(Edit,_assets,1080);
                parts.Add(TitlePart.Capture(item with{Card=picture,Top=(int)Math.Round((box.Y+box.Height*.5)*100/size.Height),
                    Left=(int)Math.Round((box.X+box.Width*.5)*100/size.Width)},origin));
            }
            if(parts.Count==0)throw new InvalidDataException(Ui("至少选择一张贴图或一个标题。"));
            var name=new TextBox{Text=parts.Count==1?parts[0].Card.Title:Ui("组合标题"),MaxLength=64,Header=Ui("模板名称")};
            var stack=Rail(9,true);stack.Children.Add(name);
            stack.Children.Add(Tip(UiF($"包含 {parts.Count} 个视觉片段和 {samples.Count} 段音效。再次放入时每个片段都能单独修改。")));
            var dialog=new ContentDialog{XamlRoot=_root.XamlRoot,Title=Ui("存入我的模板"),Content=stack,
                PrimaryButtonText=Ui("保存副本"),CloseButtonText=Ui("取消"),DefaultButton=ContentDialogButton.Primary};
            if(await dialog.ShowAsync()!=ContentDialogResult.Primary)return;
            var book=new TitlePackage(name.Text.Trim(),parts){Samples=samples};
            await Task.Run(()=>TitleLibrary.Save(book));
            OpenStudio(2);Notify(Ui("已保存到「我的模板」。"));
        }
        catch(Exception ex){Notify(ex.Message);}
        finally{_dialog=false;}
    }

    private async Task ImportDesigns(string[]? files=null)
    {
        if(_dialog)return;
        _dialog=true;
        try
        {
            if(files==null)
            {
                var picker=new FileOpenPicker();WinRT.Interop.InitializeWithWindow.Initialize(picker,_hwnd);
                picker.FileTypeFilter.Add(".dogsctitle");
                files=(await picker.PickMultipleFilesAsync()).Select(x=>x.Path).ToArray();
            }
            if(files.Length==0)return;
            if(files.Length>64)throw new InvalidDataException(Ui("一次最多导入 64 个模板。"));
            int ok=0;string? error=null;
            await Task.Run(()=>
            {
                foreach(var f in files)
                {
                    try{TitleLibrary.SaveData(TitleLibrary.Bounded(f,TitlePackage.MaxFile));ok++;}
                    catch(Exception ex){error=ex.Message;}
                }
            });
            OpenStudio(2);Notify(UiF($"导入 {ok} / {files.Length} 个模板。")+error);
        }
        catch(Exception ex){Notify(ex.Message);}
        finally{_dialog=false;}
    }

    private async Task ExportDesigns(TitlePackage? book)
    {
        if(_dialog)return;
        _dialog=true;
        try
        {
            if(book!=null)
            {
                var picker=new FileSavePicker{SuggestedFileName=SafeName(book.Name)};
                WinRT.Interop.InitializeWithWindow.Initialize(picker,_hwnd);
                picker.FileTypeChoices.Add(Ui("标题模板"),[".dogsctitle"]);
                var output=await picker.PickSaveFileAsync();
                if(output==null)return;
                var bytes=await Task.Run(()=>TitleLibrary.Exchange(book));
                await File.WriteAllBytesAsync(output.Path,bytes);
                Notify(Ui("已导出标题模板。"));return;
            }
            var folderPicker=new FolderPicker();folderPicker.FileTypeFilter.Add("*");
            WinRT.Interop.InitializeWithWindow.Initialize(folderPicker,_hwnd);
            var folder=await folderPicker.PickSingleFolderAsync();if(folder==null)return;
            int count=0;
            foreach(var entry in await Task.Run(TitleLibrary.Entries))
            {
                var bytes=await Task.Run(()=>TitleLibrary.Exchange(TitleLibrary.Read(entry.Id)));
                var file=await folder.CreateFileAsync(SafeName(entry.Info.Name)+".dogsctitle",Windows.Storage.CreationCollisionOption.GenerateUniqueName);
                await File.WriteAllBytesAsync(file.Path,bytes);count++;
            }
            Notify(UiF($"已导出 {count} 个模板。"));
        }
        catch(Exception ex){Notify(ex.Message);}
        finally{_dialog=false;}
    }
}

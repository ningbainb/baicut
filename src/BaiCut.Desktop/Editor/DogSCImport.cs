using System.Text.Json;
using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private static bool IsDogProject(string path) =>
        string.Equals(Path.GetFileName(path),"project.json",StringComparison.OrdinalIgnoreCase) &&
        Path.GetDirectoryName(path)?.EndsWith(".dogscproject",StringComparison.OrdinalIgnoreCase) == true;

    private async Task PickDogProject(bool append=false)
    {
        if (_loading || _dialog || Working) return;
        _dialog = true;
        string? file=null;
        try
        {
            var picker=new FolderPicker { SuggestedStartLocation=PickerLocationId.VideosLibrary };
            picker.FileTypeFilter.Add("*");
            WinRT.Interop.InitializeWithWindow.Initialize(picker,_hwnd);
            var package=await picker.PickSingleFolderAsync();
            if(package==null) return;
            file=Path.Combine(package.Path,"project.json");
            if(!IsDogProject(file) || !File.Exists(file)) { Notify(Ui("请选择包含 project.json 的 .dogscproject 文件夹。")); return; }
        }
        catch(Exception ex) { Notify(Ui("无法选择 Mac 工程。") + ex.Message); return; }
        finally { _dialog=false; }
        if(file!=null) await ImportMany([file],appendProject:append);
    }

    private async Task<string?> ChooseDestinationForDog(string file)
    {
        var confirm = new ContentDialog { XamlRoot=_root.XamlRoot, Title=Ui("导入 Mac 工程副本"),
            Content=Ui("选一个新位置保存媒体和可编辑的 BaiCut 工程，原文件保持不变。可迁移常速切点、标记、字幕、指针及部分叠加轨。复杂动效和调色可能不同，详情会写入迁移说明。"),
            PrimaryButtonText=Ui("选择保存位置"), CloseButtonText=Ui("取消") };
        if(await confirm.ShowAsync()!=ContentDialogResult.Primary) return null;
        var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.VideosLibrary };
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker,_hwnd);
        var destination = await picker.PickSingleFolderAsync();
        if(destination==null) return null;
        string relative=Path.GetRelativePath(Path.GetDirectoryName(file)!,destination.Path);
        if (!Path.IsPathRooted(relative) && relative!=".." && !relative.StartsWith(@"..\",StringComparison.Ordinal))
            throw new InvalidDataException(Ui("请选择 Mac 工程包以外的目录。"));
        return destination.Path;
    }

    // DogSC ProjectMediaModel, ProjectTimeline and PostProductionModel, upstream f57b469.
    private static JsonElement Field(JsonElement obj,string key) =>
        obj.ValueKind==JsonValueKind.Object && obj.TryGetProperty(key,out var value) ? value : default;
    private static string Value(JsonElement obj,string key,string fallback="") =>
        Field(obj,key) is { ValueKind:JsonValueKind.String } s ? s.GetString() ?? fallback : fallback;
    private static double Number(JsonElement obj,string key,double fallback=0) =>
        Field(obj,key) is { ValueKind:JsonValueKind.Number } n && n.TryGetDouble(out var d) && double.IsFinite(d) ? d : fallback;
    private static IEnumerable<JsonElement> Items(JsonElement obj,string key)
    {
        var v=Field(obj,key);
        if (v.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) yield break;
        if (v.ValueKind!=JsonValueKind.Array || v.GetArrayLength()>20000) throw new InvalidDataException(Ui("Mac 工程轨道数据无效。"));
        foreach (var i in v.EnumerateArray()) yield return i;
    }
    private static long MacTicks(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < -.00001 || seconds>86400) throw new InvalidDataException(Ui("Mac 工程时间范围无效。"));
        return (long)Math.Round(Math.Max(0,seconds)*90000);
    }

    // Every imported file must lie inside this package, including intermediate directories.
    private static string PackageFile(string folder,string relative,params string[] extensions)
    {
        if(string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative) || relative.Contains(':') ||
            !extensions.Contains(Path.GetExtension(relative),StringComparer.OrdinalIgnoreCase))
            throw new InvalidDataException(Ui("工程包含不支持的素材类型或外部路径。请在 Mac 上先收集素材。"));
        var path=folder;
        foreach(string component in relative.Split('/','\\'))
        {
            if(component is "" or "." or ".." || component.EndsWith('.') || component.EndsWith(' '))
                throw new InvalidDataException(Ui("工程引用不在包内。"));
            path=Path.Combine(path,component);
            if((File.GetAttributes(path) & FileAttributes.ReparsePoint)!=0)
                throw new InvalidDataException(Ui("请将链接的文件替换为实际素材。"));
        }
        return path;
    }

    private static PointerRecording? ReadMacPointers(string path,CancellationToken token,List<KeyboardEvent> keys)
    {
        if(new FileInfo(path).Length>96*1024*1024) throw new InvalidDataException(Ui("Mac 指针文件过大。"));
        var samples=new List<PointerSample>();
        foreach(string line in File.ReadLines(path))
        {
            token.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(line)) continue;
            if(line.Length>16384 || samples.Count>=PointerPath.Maximum) throw new InvalidDataException(Ui("指针记录超出范围。"));
            using var doc=JsonDocument.Parse(line);
            var record=doc.RootElement;
            if(TryKey(Value(record,"keyboardActivity"),out var action))
            {
                if(keys.Count<96000)keys.Add(new(MacTicks(Number(record,"time")),action));continue;
            }
            var point=Field(record,"location");
            if (point.ValueKind!=JsonValueKind.Object) continue;
            long tick=MacTicks(Number(record,"time"));
            bool pressed=Value(record,"kind") is "leftClick" or "rightClick";
            double x=Number(point,"x",-1), y=Number(point,"y",-1);
            bool inside=x is >=0 and <=1 && y is >=0 and <=1 && Field(record,"outsideCaptureClick").ValueKind!=JsonValueKind.True;
            var shape=Value(record,"cursorAssetID").ToLowerInvariant() switch
            {
                "hand" or "pointinghand" => CursorShape.Hand, "ibeam" or "text" => CursorShape.Text,
                "crosshair" => CursorShape.Cross, "resizeleftright" => CursorShape.Horizontal,
                "resizeupdown" => CursorShape.Vertical, _=>CursorShape.Arrow
            };
            bool drag=Field(record,"isDragging").ValueKind==JsonValueKind.True;
            samples.Add(inside ? new(tick,x,y,true,pressed,shape,Dragging:drag) : new(tick,0,0,false));
        }
        if(!samples.Any(s=>s.Visible))return null;
        var sorted=samples.OrderBy(s=>s.Tick).ThenByDescending(s=>s.Click).DistinctBy(s=>s.Tick).ToArray();
        PointerPath.Validate(sorted);
        return new(sorted,LensMode.Clicks);
    }

    private static void MacRegions(JsonElement timeline,List<EditClip> clips,long duration,HashSet<string> notes)
    {
        var rows=Items(timeline,"mosaicClips").ToArray();
        if(rows.Length==0)return;
        static InvalidDataException Bad() => new(Ui("局部效果的位置、时间或样式无法安全迁移。请先在 Mac 核对并合入原片。"));
        if(rows.Length>1024)throw Bad();
        var effects=new List<ScreenRegion>(rows.Length);
        foreach(var row in rows)
        {
            var timing=Field(row,"timing");
            var rect=Field(row,"sourceRect");
            long start=MacTicks(Number(timing,"startTime",-1)),end=start+MacTicks(Number(timing,"duration",-1));
            if(start>=duration || end>duration+3000)throw Bad();
            var style=Value(row,"style") switch
            { "blur"=>RegionKind.Blur,"spotlight"=>RegionKind.Spotlight,_=>throw Bad() };
            var fade=Value(row,"transitionStyle",style==RegionKind.Spotlight?"smooth":"none") switch
            { "none"=>RegionTransition.None,"linear"=>RegionTransition.Linear,"smooth"=>RegionTransition.Smooth,_=>throw Bad() };
            int Millis(string field)=>checked((int)Math.Round(Number(row,field,.3)*1000));
            var effect=new ScreenRegion(start,end,Number(rect,"x",-1),Number(rect,"y",-1),
                Number(rect,"width",-1),Number(rect,"height",-1),style,Number(row,"intensity",-1),
                Number(row,"spotlightDimming",.22),Number(row,"cornerRadius",-1),fade,
                Millis("transitionInDuration"),Millis("transitionOutDuration"));
            effect.Validate();
            effects.Add(effect);
        }
        long offset=0;
        int total=0;
        effects.Sort((a,b)=>a.Start.CompareTo(b.Start));
        for(int i=0;i<clips.Count;i++)
        {
            var c=clips[i];
            long shift=c.Start-offset;
            var list=new List<ScreenRegion>();
            foreach(var effect in effects)
            {
                if(effect.Start>=offset+c.Length)break;
                if(effect.End<=offset)continue;
                if(++total>20000)throw Bad();
                list.Add(effect with {Start=effect.Start+shift,End=effect.End+shift});
            }
            if(list.Count!=0)clips[i]=c with {Regions=list.ToArray()};
            offset+=c.Length;
        }
        notes.Add(Ui("已迁移聚光与局部柔化。柔化不保证隐藏敏感内容，请核对所有边界帧，必要时改用纯黑遮挡。"));
    }

    // Preserve the original animation phase across main-track cuts and source changes.
    private static void MacZoom(JsonElement timeline,List<EditClip> clips,long duration,HashSet<string> notes)
    {
        var moves=new List<ZoomMove>();
        foreach(var zoom in Items(timeline,"zoomClips").OrderBy(z=>Number(z,"startTime")))
        {
            long start=MacTicks(Number(zoom,"startTime")),end=MacTicks(Number(zoom,"endTime"));
            int percent=(int)Math.Round(100*Math.Clamp(Number(zoom,"scale",1.6),1,4));
            if(Value(zoom,"target")=="overlayVideo" || start>=end || start>=duration || percent<105 ||
                moves.Count>=1024 || moves.Count>0 && start<moves[^1].End)
            {notes.Add(Ui("画中画、重叠或超范围的缩放需手动核对。"));continue;}
            var focus=Field(zoom,"focus");
            var custom=Field(zoom,"customCurve");
            float Axis(string name,double def)=>(float)Math.Clamp(Number(custom,name,def),0,1);
            var curve=Value(zoom,"easing") switch
            {
                "线性" or "linear"=>new SpatialCurve(0,0,1,1),
                "二次方缓动" or "quadratic"=>SpatialCurve.Quadratic,
                "五次平滑" or "quintic"=>new SpatialCurve(.82f,0,.18f,1),
                "自定义曲线" or "custom"=>new SpatialCurve(Axis("x1",.65),Axis("y1",0),Axis("x2",.35),Axis("y2",1)),
                _=>null
            };
            int Ms(string field)=>(int)Math.Round(1000*Math.Clamp(Number(zoom,field,.5),0,60));
            moves.Add(new(start,end,Math.Clamp(Number(focus,"x",.5),0,1),Math.Clamp(Number(focus,"y",.5),0,1),
                percent,Ms("enterDuration"),Ms("exitDuration"),Value(zoom,"paceMode") switch
                {"缓缓推进" or "slowPush"=>ZoomPace.SlowPush,"缓缓拉远" or "pullBack"=>ZoomPace.PullBack,_=>ZoomPace.Hold},
                curve,Value(zoom,"origin") is "自动" or "automatic"));
        }
        if(moves.Count==0)return;
        long at=0;
        for(int i=0;i<clips.Count;i++)
        {
            var clip=clips[i];
            var look=clip.Pointer??new PointerLook(LensMode.Fixed,Visible:false,Rings:false);
            long shift=clip.Start-at;
            var local=moves.Where(m=>m.Start<at+clip.Length && m.End+m.ExitMs*90L>at)
                .Select(m=>m with {Start=m.Start+shift,End=m.End+shift}).ToArray();
            if(local.Length>0)clips[i]=clip with {Pointer=look with {Moves=local}};
            at+=clip.Length;
        }
        notes.Add(Ui("主轨缩放已迁移。请核对跟随焦点和相接的 3D 镜头。"));
    }

    private static void MacSpatial(JsonElement project,JsonElement timeline,List<EditClip> clips,long duration,HashSet<string> notes)
    {
        var imported = new List<SpatialShot>();
        var global = Field(Field(project,"motion"),"lens");
        static int Rounded(JsonElement obj,string key,double def,int factor,int min,int max) =>
            (int)Math.Round(Math.Clamp(Number(obj,key,def)*factor,min,max));
        foreach (var move in Items(timeline,"screenMotionClips").OrderBy(m=>Number(Field(m,"timing"),"startTime")))
        {
            var timing=Field(move,"timing"); var target=Field(move,"target"); var pos=Field(target,"position");
            long start=MacTicks(Number(timing,"startTime"));
            long hold=MacTicks(Number(timing,"duration"));
            if (hold<1 || start>=duration || target.ValueKind!=JsonValueKind.Object) { notes.Add(Ui("忽略了无效或超时的 3D 运镜。")); continue; }
            if (imported.Count>0 && (imported[^1].End>start ||
                Math.Abs(imported[^1].End-90L*imported[^1].ExitMs-start)<=750))
            {
                var last=imported[^1];
                if (last.Start>=start) { notes.Add(Ui("重叠 3D 运镜保留最先出现的镜头。"));continue; }
                imported[^1]=last with { End=start,ExitMs=0 };

            }
            int exit=Rounded(timing,"returnDuration",0,1000,0,60000);
            var lens=Field(move,"lensOverride");
            if (lens.ValueKind!=JsonValueKind.Object) lens=global;
            var entrance=Value(move,"entrance") switch { "左侧"=>SlideFrom.Left,"右侧"=>SlideFrom.Right,"上方"=>SlideFrom.Top,"下方"=>SlideFrom.Bottom,_=>SlideFrom.None };
            bool follow=Value(move,"origin") is "automatic" or "自动";
            int blur=Field(lens,"motionBlurEnabled").ValueKind==JsonValueKind.True ? Rounded(lens,"motionBlurStrength",.4,100,0,100) : 0;
            int depth=Field(lens,"usesDiagonalFocus").ValueKind==JsonValueKind.True ? Rounded(lens,"depth",.55,100,0,100) : 0;
            string easing=Value(timing,"easing");
            var curve=Field(timing,"customCurve");
            float Unit(JsonElement v,string key,double def=0)=>(float)Math.Clamp(Number(v,key,def),0,1);
            var bezier=easing switch
            {
                "二次方缓动" or "quadratic"=>SpatialCurve.Quadratic,
                "自定义曲线" or "custom"=>new SpatialCurve(Unit(curve,"x1",.65),Unit(curve,"y1"),Unit(curve,"x2",.35),Unit(curve,"y2",1)),
                _=>null
            };
            imported.Add(new SpatialShot(start,start+hold+exit*90L,
                Rounded(target,"rotationX",0,1,-75,75),Rounded(target,"rotationY",0,1,-75,75),
                Rounded(target,"rotationZ",0,1,-180,180),Rounded(target,"scale",1,100,20,500),
                Rounded(target,"perspective",.65,100,0,200),Rounded(timing,"leadInDuration",.7,1000,0,60000),exit,blur,
                Rounded(pos,"x",.5,100,0,100),Rounded(pos,"y",.5,100,0,100),follow,
                Field(move,"dynamicTilt").ValueKind==JsonValueKind.True,entrance,
                easing switch { "线性" or "linear"=>LensEasing.Linear,"弹簧" or "spring"=>LensEasing.Spring,
                    "五次平滑" or "quintic"=>LensEasing.Quintic,_=>LensEasing.Cubic }, Softness:depth,
                SlowPush:Value(move,"paceMode") is "缓缓推进" or "slowPush",Curve:bezier,
                LeadOffset:Unit(timing,"leadInProgressOffset"),ReturnOffset:Unit(timing,"returnProgressOffset")));
        }
        if(imported.Count==0) return;
        notes.Add(Ui("已迁移屏幕 3D、锚点、倾角、入场和运动模糊。已保留慢推、曲线和相邻镜头衔接，请核对动态跟随和取景差异。"));
        long time=0;
        for(int i=0,first=0;i<clips.Count;i++)
        {
            var clip=clips[i];
            while(first<imported.Count && imported[first].End<=time) first++;
            var list=new List<SpatialShot>();
            // One neighbour on either side is enough to reconstruct a cut inside a blend.
            for(int j=Math.Max(0,first-1);j<imported.Count;j++)
            {
                var shot=imported[j];
                if(shot.End<=time && (j+1>=imported.Count || imported[j+1].Start>=time+clip.Length ||
                    imported[j+1].Start-shot.End>750))continue;
                bool after=shot.Start>=time+clip.Length;
                if(after && (j==0 || imported[j-1].End<=time || shot.Start-imported[j-1].End>750))break;
                list.Add(shot with {Start=shot.Start-time+clip.Start,End=shot.End-time+clip.Start});
                if(after) break;
            }
            if (list.Count>0) clips[i]=clip with {Spatial=list.ToArray()};
            time+=clip.Length;
        }
    }

    private static LensFinish? MacFinish(JsonElement scene)
    {
        var lens = Field(Field(scene, "motion"), "lens");
        if (lens.ValueKind != JsonValueKind.Object ||
            !Enum.TryParse<LensMaterial>(Value(lens, "texture", "none"), true, out var material) ||
            !Enum.IsDefined(material)) return null;
        int Percent(string key, double fallback) => (int)Math.Round(Math.Clamp(Number(lens,key,fallback),0,1)*100);
        return new(material, Percent("textureStrength",.55), Percent("scanlineStrength",.5));
    }

    private static CanvasLook MacCanvas(JsonElement canvas)
    {
        int aspect=Value(canvas,"aspectRatio") switch { "16:9"=>1,"9:16"=>2,"1:1"=>3,"4:3"=>4,"3:4"=>5,"2.39:1"=>6,"1:2.39"=>7,"自定义"=>8,_=>0 };
        int frame=Value(canvas,"screenFrame") switch
        {
            "windowLight"=>1,"windowDark"=>2,"browserLight"=>3,"browserDark"=>4,
            "devicePhone" or "devicePhonePortrait" or "devicePhoneLandscape"=>5,
            "deviceTablet" or "deviceTabletPortrait" or "deviceTabletLandscape"=>6,_=>0
        };
        var custom=Field(canvas,"customAspectRatio");
        int w=(int)Math.Clamp(Number(custom,"width",16),1,16384),h=(int)Math.Clamp(Number(custom,"height",9),1,16384);
        if(aspect==8&&w/(double)h is <.1 or >10)aspect=0;
        var title=Value(canvas,frame is 3 or 4 ? "screenFrameBrowserAddress" : "screenFrameTitle");
        return new(aspect,(int)Math.Clamp(Math.Round(Number(canvas,"padding")/10.8),0,30),0,
            (int)Math.Clamp(Math.Round(Number(canvas,"cornerRadius")/10.8),0,12),
            (int)Math.Clamp(Math.Round(Number(canvas,"shadowStrength")*100),0,100),
            FrameKind:frame,FrameText:title[..Math.Min(title.Length,120)]){RatioWidth=aspect==8?w:0,RatioHeight=aspect==8?h:0};
    }

    private async Task<string> ConvertDogProject(string path,string destination,CancellationToken token)
    {
        var info = new FileInfo(path);
        if(!IsDogProject(path) || !info.Exists || info.Length > 16 * 1024 * 1024 || info.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidDataException(Ui("Mac 工程清单不存在或过大。"));
        await using var stream=info.OpenRead();
        using var doc=await JsonDocument.ParseAsync(stream,cancellationToken:token);
        var project=doc.RootElement;
        int version=Field(project,"version").GetInt32();
        if(version is <23 or >28)throw new InvalidDataException(Ui("当前只支持 DogSC 23 至 28 版工程。"));
        var timeline=Field(project,"timeline");
        var generalAudio=Field(project,"audio");
        var audioOverrides=MacSegmentAudio(timeline);
        var cameraMoves=Items(timeline,"cameraMotionClips").OrderBy(c=>Number(Field(c,"timing"),"startTime")).ToArray();
        var inputKeys=new Dictionary<Guid,KeyboardEvent[]>();
        var globalCanvas=MacCanvas(Field(project,"canvas")) with{Finish=MacFinish(project)};
        int rate=Number(Field(project,"exportSettings"),"frameRate",30)>=50?60:30;
        var setup=new ProjectSetup(globalCanvas.Aspect,rate){Width=globalCanvas.RatioWidth,Height=globalCanvas.RatioHeight};
        if(MacFlag(project,"awaitingFirstImport"))return await CreateBlankFile(Value(project,"title",Ui("未命名项目")),destination,setup,token);
        var sequence=Field(timeline,"sourceSequence");
        string kind=Value(sequence,"kind","fullRecording");
        if(kind is not ("fullRecording" or "edited")) throw new InvalidDataException(Ui("不认识这类主轨。"));
        string folder=info.DirectoryName!;
        var notes=new HashSet<string> { UiF($"DogSC v{version} · 已新建可编辑副本，原包未写入。"),
            Ui("画布边距、圆角、字幕样式、轨迹和自动运镜使用 Windows 渲染方式，分享前请预览核对。") };
        Guid primary=Guid.Parse("00000000-0000-0000-0000-000000000001");
        var manifests=new Dictionary<Guid,JsonElement>{{primary,Field(project,"media")}};
        foreach(var source in Items(project,"additionalSources"))
            manifests.Add(source.GetProperty("id").GetGuid(),Field(source,"media"));
        var files=new Dictionary<Guid,FileRef>();
        var tracks=new Dictionary<Guid,PointerRecording>();
        var clips=new List<EditClip>();
        var extras=new List<LayerReference>();
        var paths=new Dictionary<string,Guid>(StringComparer.OrdinalIgnoreCase);
        var style=Field(project,"cursorStyle");
        var layerCache=new Dictionary<(string,LayerType),(Guid Id,long Duration)>();
        long duration=0;
        var segments=kind=="edited" ? Items(sequence,"segments").ToArray() : new JsonElement[1];
        if(segments.Length is <1 or >10000)throw new InvalidDataException(Ui("Mac 工程没有有效主轨。"));
        foreach(var segment in segments)
        {
            token.ThrowIfCancellationRequested();
            if(Math.Abs(Number(segment,"playbackRate",1)-1)>.00001)
                throw new InvalidDataException(Ui("此工程含变速主轨，请在 Mac 先渲染变速段，以免字幕与画面错位。"));
            var inserted=Field(segment,"media");
            bool extra=inserted.ValueKind==JsonValueKind.Object;
            var id=Field(segment,"sourceID") is { ValueKind:JsonValueKind.String } sourceId ? sourceId.GetGuid() : primary;
            if(!extra && !manifests.ContainsKey(id)) throw new InvalidDataException(Ui("找不到片段的录制源。"));
            var media=extra ? default : manifests[id];
            var screen=Field(media,"screen");
            string file=PackageFile(folder,extra ? Value(inserted,"path") : Value(screen,"relativePath","media/device-0001.mov"),Formats);
            if(extra) id=paths.TryGetValue(file,out var found) ? found : Guid.NewGuid();
            if(!files.ContainsKey(id))
            {
                if(files.Count>=512) throw new InvalidDataException(Ui("素材数量过多。"));
                var video=await VideoAsset.Load(file,id);
                string events=Value(Field(media,"pointerEvents"),"relativePath");
                if(events!="")
                {
                    var eventPath=PackageFile(folder,events,".jsonl");
                    var keys=new List<KeyboardEvent>();
                    var recording=await Task.Run(()=>ReadMacPointers(eventPath,token,keys),token);
                    if(keys.Count>0)inputKeys[id]=keys.OrderBy(k=>k.Tick).ToArray();
                    if(recording!=null)tracks[id]=recording;
                }
                paths[file]=id;
                files[id]=new(id,file,video.Duration,tracks.ContainsKey(id));
            }
            long begin=MacTicks(Number(segment,"sourceStart")+Number(screen,"sourceStartTime")-Number(screen,"startOffset"));
            long length=kind=="edited" ? MacTicks(Number(segment,"sourceDuration")) : files[id].Length-begin;
            if(length<=0 || begin+length>files[id].Length+3000)throw new InvalidDataException(Ui("剪辑点超出原片时长，请核对录屏素材。"));
            length=Math.Min(length,files[id].Length-begin);
            var sceneStyle=Field(segment,"sceneStyle");
            var motion=Field(sceneStyle,"motion");
            if(motion.ValueKind!=JsonValueKind.Object)motion=Field(project,"motion");
            var travel=Value(motion,"cursor");
            PointerLook? pointer=tracks.ContainsKey(id) ? new PointerLook(Visible:Field(style,"isVisible").ValueKind!=JsonValueKind.False,
                HideWhenIdle:Field(style,"hideWhenIdle").ValueKind==JsonValueKind.True,
                Rings:Field(style,"showsClickEffect").ValueKind!=JsonValueKind.False,
                Press:Field(style,"pressesOnClick").ValueKind!=JsonValueKind.False,
                Smooth:travel is not ("无" or "none")){Glide=travel is "灵动" or "glide"} : null;
            var segmentId=Guid.TryParse(Value(segment,"id"),out var key)?key:Guid.Empty;
            var overrides=audioOverrides.GetValueOrDefault(segmentId);
            var segmentCanvas=Field(sceneStyle,"canvas");
            var crop=MacCrop(Field(segment,"crop"),notes)??MacCrop(Field(Field(project,"canvas"),"crop"),notes);
            var layout=segmentCanvas.ValueKind==JsonValueKind.Object||crop!=null
                ?ClipLayout.From(segmentCanvas.ValueKind==JsonValueKind.Object?MacCanvas(segmentCanvas):globalCanvas) with{Crop=crop}:null;
            clips.Add(new EditClip(Guid.NewGuid(),id,begin,length,MacVolume(generalAudio,overrides,false)){
                Pointer=pointer,Finish=MacFinish(sceneStyle),Layout=layout,Rotation=MacRotation(segment)});
            if(extra&&Value(inserted,"titleSceneID") is {Length:>0} titleId&&TitleCatalog.Find(titleId) is not null)
            {
                var timing=JsonSerializer.SerializeToElement(new{titleSceneID=titleId,properties=Field(inserted,"properties").ValueKind==JsonValueKind.Object?
                    Field(inserted,"properties"):JsonSerializer.SerializeToElement(new{}),timing=new{startTime=duration/90000d,duration=length/90000d}});
                var element=TitlePackage.FromMac(timing,default,true);
                extras.Add(new("",element.Layer(0,duration+length)));
            }
            foreach(var (slot,type) in new[]{("microphone",LayerType.Mic),("camera",LayerType.Video)})
            {
                var input=Field(media,slot);
                var relative=Value(input,"relativePath");
                if(relative=="")continue;
                var linked=PackageFile(folder,relative,type==LayerType.Video ? Formats : Sounds);
                double shift=Number(input,"sourceStartTime")-Number(input,"startOffset");
                if(Math.Abs(Number(input,"sourceTimeScale",1)-1)>.000001 || Items(input,"syncAnchors").Any())
                    notes.Add(Ui("副轨的分段时钟校准需手动复核，已使用起始偏移。"));
                long pos=begin+(long)Math.Round(shift*90000);
                long trim=Math.Max(0,-pos);
                if(trim>=length) continue;
                var camera=Field(sceneStyle,"camera");
                if(camera.ValueKind!=JsonValueKind.Object)camera=Field(project,"camera");
                await AddLayerSource(linked,type,duration+trim,length-trim,Math.Max(0,pos),
                    type==LayerType.Video?camera:default,type==LayerType.Video,type==LayerType.Mic?MacVolume(generalAudio,overrides,true):null);
            }
            duration+=length;
        }

        var cues=new List<CaptionCue>();
        foreach(var cue in Items(timeline,"subtitleCues"))
        {
            var timing=Field(cue,"timing");
            long start=MacTicks(Number(timing,"startTime"));
            long end=Math.Min(duration,start+MacTicks(Number(timing,"duration")));
            string text=Value(cue,"text"), secondary=Value(cue,"secondaryText");
            if(end<=start || string.IsNullOrWhiteSpace(text)) { notes.Add(Ui("空白或超出主轨范围的字幕已略过。"));continue; }
            cues.Add(new(Guid.NewGuid(),start,end,text,secondary));
        }
        var marks=new List<EditorMark>();
        foreach(var m in Items(project,"recordingMarkers"))
        {
            var id=Field(m,"sourceID") is { ValueKind:JsonValueKind.String } s ? s.GetGuid() : primary;
            if(!files.ContainsKey(id))continue;
            string label=Value(m,"name").Trim();
            if(label.Length>120)label=label[..(char.IsHighSurrogate(label[119])?119:120)];
            marks.Add(new(id,MacTicks(Number(m,"sourceTime")),MacTicks(Number(m,"duration")),
                label.Length>0 ? label : null));
        }
        foreach(var (list,type) in new[]{("videoClips",LayerType.Video),("audioClips",LayerType.Audio),("stickerClips",LayerType.Photo)})
        {
            foreach(var overlay in Items(timeline,list))
            {
                string relative=Value(overlay,type==LayerType.Photo ? "relativePath" : "sourcePath");
                if(type==LayerType.Photo&&TitlePackage.MacSticker(overlay) is {} vector&&vector.Start<duration)
                {
                    extras.Add(new("",vector.Layer(0,duration)));continue;
                }
                if(relative=="" && type==LayerType.Photo) { notes.Add(Ui("无法识别的贴图需重新导入。"));continue; }
                if(Math.Abs(Number(overlay,"playbackRate",1)-1)>.00001)
                { notes.Add(Ui("变速叠加素材未迁移。"));continue; }
                string file=PackageFile(folder,relative,type==LayerType.Photo ? Photos : type==LayerType.Audio ? Sounds : Formats);
                var timing=Field(overlay,"timing");
                long start=MacTicks(Number(timing,"startTime"));
                long length=Math.Min(duration-start,MacTicks(Number(timing,"duration")));
                if(length>0) await AddLayerSource(file,type,start,length,MacTicks(Number(overlay,"sourceStart")),overlay);
            }
        }
        foreach(var overlay in Items(timeline,"animationClips"))
        {
            token.ThrowIfCancellationRequested();
            var timing=Field(overlay,"timing");var pos=Field(overlay,"position");
            long start=MacTicks(Number(timing,"startTime"));
            long length=Math.Min(duration-start,MacTicks(Number(timing,"duration")));
            if(length<1)continue;
            var card=MacTitle(overlay,folder,notes);
            if(card==null){notes.Add(Ui("含脚本、外部资源或未识别的 HTML 动效未执行。请在 Mac 上导出分层标题或视频。"));continue;}
            extras.Add(new("",new LayerClip(Guid.NewGuid(),LayerType.Motion,start,length,MacTicks(Number(overlay,"timeOffset")),0,
                P100(overlay,"width",1,5),P100(pos,"x",.5),P100(pos,"y",.5),P100(overlay,"opacity",1)){Card=card}));
            var sound=Field(overlay,"soundtrack");
            string audio=Value(sound,"path");
            if(audio!=""&&!audio.StartsWith("effect:",StringComparison.Ordinal)&&!MacFlag(sound,"isMuted")&&
                Sounds.Contains(Path.GetExtension(audio),StringComparer.OrdinalIgnoreCase))
                await AddLayerSource(PackageFile(folder,audio,Sounds),LayerType.Audio,start,length,MacTicks(Number(overlay,"timeOffset")),sound);
        }
        MacTextureRanges(timeline,clips,duration,notes);
        if(cameraMoves.Length>0)notes.Add(Ui("已按摄像头源时间迁移位置、全屏、圆角和进出场。请核对过渡。"));
        MacZoom(timeline,clips,duration,notes);
        MacRegions(timeline,clips,duration,notes);
        MacSpatial(project,timeline,clips,duration,notes);
        var canvas=globalCanvas;
        var mix=MacSounds(generalAudio);
        var keyboard=MacKeyEdits(timeline,segments,clips,inputKeys,duration,notes);
        var captions=new CaptionTrack(cues.OrderBy(c=>c.Start));
        _=new EditSession(files.ToDictionary(e=>e.Key,e=>e.Value.Length),clips,canvas,extras.Select(e=>e.Layer),captions,mix,keyboard);
        var title=Value(project,"title");
        if(string.IsNullOrWhiteSpace(title)) title=Path.GetFileNameWithoutExtension(folder);
        var output=new ProjectFile(17,title,files.Values.ToArray(),clips.ToArray(),canvas,marks.ToArray(),0,0,
            extras.ToArray(),captions.Cues.ToArray(),Sounds:mix,Keys:keyboard){Setup=setup};
        return await CopyProject(output,destination,null,token,tracks,string.Join(Environment.NewLine,notes),inputKeys);

        async Task AddLayerSource(string file,LayerType type,long start,long length,long offset,JsonElement details,bool portrait=false,double? overrideVolume=null)
        {
            if(!layerCache.TryGetValue((file,type),out var source))
            {
                if (layerCache.Count>=120) throw new InvalidDataException(Ui("叠加素材过多。"));
                var track=await StudioTrack.Load(file,type);
                source=(Guid.NewGuid(),track.Duration);
                layerCache.Add((file,type),source);
            }
            length=Math.Min(length,source.Duration-offset);
            if(length<=0) { notes.Add(Ui("部分副轨超出可用素材范围。"));return; }
            var position=Field(details,"position");
            int size=(int)Math.Clamp(Math.Round(Number(details,"width",.28)*100),5,100);
            int Place(string key) => position.ValueKind!=JsonValueKind.Object ? 92 :
                (int)Math.Clamp(Math.Round((Number(position,key,.5)*100-size*.5)*100/Math.Max(1,100-size)),0,100);
            double volume=Field(details,"isMuted").ValueKind==JsonValueKind.True ? 0 : Math.Clamp(Number(details,"volume",1),0,1);
            int zoom=(int)Math.Clamp(Math.Round(Number(details,"contentScale",1)*100),100,400);
            var layer=new LayerClip(Guid.NewGuid(),type,start,length,offset,overrideVolume??volume,size,Place("x"),Place("y"),
                (int)Math.Clamp(Math.Round(Number(details,"opacity",1)*100),0,100)){SharedSource=source.Id,
                Rotation=type==LayerType.Video?MacRotation(details):null,
                Framing=type==LayerType.Video && zoom>100 ? new VideoFraming(zoom,50,50) : null};
            if(portrait)
            {
                int Pct(JsonElement row,string key,double fallback,int min=0,int max=100) =>
                    (int)Math.Clamp(Math.Round(Number(row,key,fallback)*100),min,max);
                var shape=MacShape(Value(details,"shape"));
                var focus=Field(details,"contentPosition");
                var crop=new VideoFraming(zoom,Pct(focus,"x",.5),Pct(focus,"y",.5));
                layer=layer with {
                    Scale=Pct(details,"size",.29,5),Left=Pct(position,"x",.96),Top=Pct(position,"y",.47),
                    Opacity=Field(details,"isHidden").ValueKind==JsonValueKind.True?0:layer.Opacity,
                    Portrait=new PortraitStyle(shape,Pct(details,"roundness",.5),
                        (int)Math.Clamp(Math.Round(Number(details,"borderWidth",3)),0,18),
                        Pct(details,"shadowStrength",.25),Pct(details,"scaleDuringZoom",.7,10,200),
                        Field(details,"isMirrored").ValueKind!=JsonValueKind.False){Moves=MacCameraMoves(cameraMoves,details,start,length,offset)},
                    Framing=crop==VideoFraming.Default?null:crop
                };
                if(Number(Field(details,"beauty"),"smoothing")>0||Number(Field(details,"beauty"),"whitening")>0)
                    notes.Add(Ui("摄像头美颜请在 Windows 上复核。"));
            }
            if(type==LayerType.Photo && Enum.TryParse<StickerMotion>(Value(details,"animation"),true,out var entry) && Enum.IsDefined(entry))
            {
                var curve=Enum.TryParse<ElementCurve>(Value(details,"animationCurve"),true,out var shape) &&
                    Enum.IsDefined(shape)?shape:ElementCurve.Swift;
                StickerMotion? exit=Enum.TryParse<StickerMotion>(Value(details,"exitAnimation"),true,out var departure) &&
                    Enum.IsDefined(departure)?departure:null;
                int Ms(string key)=>(int)Math.Round(1000*Math.Clamp(Number(details,key,.35),0,5));
                layer=layer with {Animation=new(entry,exit,curve,Ms("enterDuration"),Ms("exitDuration"))};
            }
            extras.Add(new(file,layer));
        }
    }
}

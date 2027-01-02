#if BAICUT_DIAGNOSTICS
using System.Text.Json;
using BaiCut.Core;
using BaiCut.Media.Windows;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private Action? _beforeProjectFlush;
    private async Task VerifyWriteSafety(string file)
    {
        var original=await File.ReadAllBytesAsync(file);
        var state=Edit;
        async Task Same()
        {
            var actual=await File.ReadAllBytesAsync(file);
            if(!ReferenceEquals(Edit,state)||!original.SequenceEqual(actual))
                throw new InvalidOperationException("Original project changed");
        }
        async Task RejectWrite()
        {
            try{await Persist(file);throw new InvalidOperationException("Unexpected write");}
            catch(Exception e)when(e is IOException or UnauthorizedAccessException){ }
            await Same();
        }
        using(File.Open(file,FileMode.Open,FileAccess.Read,FileShare.Read))await RejectWrite();
        _beforeProjectFlush=()=>throw new IOException("Simulated full disk",unchecked((int)0x80070070));
        try{await RejectWrite();}finally{_beforeProjectFlush=null;}
        string home=Path.GetDirectoryName(file)!;
        var input=await ReadManifest(file);
        var path=Path.Combine(home,"invalid.baicut.json");
        foreach(var bad in new[]{input with{Schema=19},input with{Assets=[input.Assets[0] with{Path="absent.mp4"}]}})
        {
            await File.WriteAllBytesAsync(path,EncodeProject(bad));
            try{await LoadProject(path);throw new InvalidOperationException("Bad project accepted");}
            catch(InvalidDataException){ }
            await Same();
        }
        File.Delete(path);
        if(Directory.EnumerateFiles(home,".*.tmp").Any())throw new IOException("Temporary manifest left over");
        Program.Trace("Locked file, failed flush, missing source and future schema left project intact");
    }

    private sealed class DemoProgress:IProgress<string>
    {
        internal string Message="";
        public void Report(string value){Message=value;Program.Trace(value);}
    }
    private async Task VerifyWorkspace35(string dir,Func<Func<bool>,string,Task> wait)
    {
        static void Check(bool test,string label)
        {
            if(!test)throw new InvalidDataException("Studio check failed: "+label);
        }
        AppStorage.DiagnosticHome=Directory.CreateDirectory(Path.Combine(dir,"fixture-data")).FullName;
        await Task.Delay(200);
        var blank=await CreateBlankFile("竖屏短片",dir,new ProjectSetup(2,60),default);
        await ImportMany([blank],false);
        Check(EmptyProject&&OutputRate==60,"empty timeline");
        await ImportMany([Path.Combine(dir,"still.png")],false);
        await wait(()=>Ready&&!_opening&&_player!=null,"still");
        Check(Edit.Look.Aspect==2&&_project==blank&&Edit.Duration==360000,"still source");
        await Persist(blank);
        await ImportMany([blank],false);
        await wait(()=>Ready&&!_opening&&_player!=null,"reopen");
        Check(OutputRate==60&&Edit.Look.Aspect==2,"project settings");
        await VerifyWriteSafety(blank);
        Program.Trace("Blank document + image + reopen OK");
        var mac=Directory.CreateDirectory(Path.Combine(dir,"演示.dogscproject")).FullName;
        File.Copy(Path.Combine(dir,"sample.mp4"),Path.Combine(mac,"screen.mp4"));
        File.Copy(Path.Combine(dir,"sample.camera.mp4"),Path.Combine(mac,"inset.mp4"));
        var seg=Guid.NewGuid();
        var example=new{
            version=28,title="BaiCut · 图层与运镜",media=new{screen=new{relativePath="screen.mp4"},
                camera=new{relativePath="inset.mp4"},pointerEvents=new{relativePath="pointer.jsonl"}},
            audio=new{matchExportLoudness=true,typingSounds=true},exportSettings=new{frameRate=30},
            camera=new{shape="圆形",position=new{x=.92,y=.91},size=.26},
            timeline=new{
                sourceSequence=new{kind="edited",segments=new[]{new{id=seg,sourceStart=0d,sourceDuration=5.8,
                    mediaRotation=new{quarterTurns=0,adjustment=1.5},crop=new{x=.01,y=.01,width=.98,height=.98}}}},
                primarySegmentAudioOverrides=new object[]{seg,new{systemVolume=.66}},showsKeyboardHints=true,
                cameraMotionClips=new[]{new{timing=new{startTime=2.3,duration=1.1,leadInDuration=.48,returnDuration=.45},
                    target=new{layout=new{kind="fullscreen"}}}},
                screenEffectClips=new[]{new{timing=new{startTime=4.0,duration=1.4},lens=new{texture="film",textureStrength=.67}}},
                stickerClips=new[]{new{timing=new{startTime=.3,duration=1.8},position=new{x=.54,y=.23},width=.17,
                    design=new{symbol="ink.arrow",ink="#2259ED",motion=new{style="gloss",bend=-.27}}}},
                animationClips=new[]{new{titleSceneID="profile",width=1,position=new{x=.5,y=.5},
                    timing=new{startTime=.1,duration=2.1},soundtrack=new{path="effect:profile",volume=.46}}},
                subtitleCues=new[]{new{text="画中画 · 进出场",timing=new{startTime=2.1,duration=1.7}}}
            }
        };
        string original=JsonSerializer.Serialize(example);
        string macPath=Path.Combine(mac,"project.json");
        await File.WriteAllTextAsync(macPath,original);
        await File.WriteAllTextAsync(Path.Combine(mac,"pointer.jsonl"),
            "{\"time\":0,\"kind\":\"move\",\"location\":{\"x\":0.36,\"y\":0.4}}\n"+
            "{\"time\":0.9,\"kind\":\"leftClick\",\"location\":{\"x\":0.37,\"y\":0.46}}\n"+
            "{\"time\":1.2,\"keyboardActivity\":\"typing\"}\n{\"time\":1.35,\"keyboardActivity\":\"typing\"}\n");
        var migrated=await ConvertDogProject(macPath,dir,default);
        Check(original==await File.ReadAllTextAsync(macPath),"read-only input");
        await ImportMany([migrated],false);
        await wait(()=>Ready&&!_opening&&_player!=null,"import");
        Check(Edit.Sounds.Adaptive&&Edit.Clips[0].Volume==.66&&Edit.Clips[0].Rotation?.Angle==1.5&&Edit.Clips[0].Layout?.Crop!=null,
            "rotation, crop and volume");
        Check(Edit.Clips[0].Textures?.Length==1&&Edit.Layers[0].Portrait?.Moves?.Length==1&&Edit.Layers.Count==3,
            "camera and screen motion + vector and template");
        Check(Edit.Keys.Enabled&&_assets.Values.First().Keys.Count==2,"keyboard timing");
        var arrow=Edit.Layers.Single(l=>l.Card?.Art?.Sticker==true);
        Check(arrow.Card!.Art!.Layers[0].Bend==-.27,"arrow");
        // Duplicating a clip must not duplicate user artwork in autosaves.
        var artwork=await TitleLibrary.Image(Path.Combine(dir,"still.png"));
        var tile=new TitleArt("studio",[new(TitleShape.Image,Png:artwork)]).Card("Cover");
        var exampleLayer=new LayerReference("",arrow with{Card=tile});
        var imageCopy=DescribeProject(dir) with{Layers=[exampleLayer,exampleLayer]};
        var packed=EncodeProject(imageCopy);
        var saved=JsonSerializer.Deserialize<ProjectFile>(packed,JsonSerializerOptions.Web)!;
        Check(saved.Pictures is {Length:1},"deduplicated artwork");
        Check(LoadPictures(saved).Layers![1].Layer.Card!.Art!.Layers[0].Png==artwork,"image round trip");
        try { LoadPictures(saved with{Pictures=[]}); throw new Exception("accepted missing picture"); }
        catch(InvalidDataException) { }
        Program.Trace("v28 migration OK · camera, look, keys, layers, audio, crop and rotation");
        OpenStudio(0);GoToCard(arrow);Seek(112500);
        await wait(()=>_artPosters.ContainsKey("chapter"),"title posters");
        await Task.Delay(120);await Inspection.SaveAsync(_root,dir,"titles",1180);
        var checkBefore=Edit;
        var sourceTrack=_player;
        SwitchLanguage();
        Check(UiText.English&&_binTitle.Text=="Media"&&_name==example.title,"live English labels");
        Check(ReferenceEquals(checkBefore,Edit)&&ReferenceEquals(sourceTrack,_player),"switch preserves edit and playback");
        await wait(()=>_artPosters.ContainsKey("chapter"),"English title posters");
        await Task.Delay(120);await Inspection.SaveAsync(_root,dir,"english",1180);
        OpenCatalog(new ProjectIndex());await Task.Delay(160);await Inspection.SaveAsync(_root,dir,"library-en",1180);
        SwitchLanguage();
        Check(!UiText.English&&_catalogWindow!=null&&ReferenceEquals(checkBefore,Edit),"live library labels");
        CloseCatalog();
        OpenStudio(1);
        await Task.Delay(350);await Inspection.SaveAsync(_root,dir,"stickers",1180);
        _=await Task.Run(()=>TitlePackage.Decode(TitleLibrary.Exchange(TitlePackage.From(arrow.Card))));
        await Workshop(arrow.Card,arrow);
        var intro=TitleCatalog.Find("chapter")! with{Words=["镜头接力","01","BAICUT"]};
        await PlaceTitle(TitlePackage.From(intro.Create()),true,0);
        Check(Edit.Clips.Count>=2&&Edit.Layers.Count==4,"primary insert");
        await wait(()=>Ready&&!_opening&&_player!=null,"insert");
        string local=Path.Combine(dir,"stage.baicut.json");
        await Persist(local);await ImportMany([local],false);
        await wait(()=>Ready&&!_opening&&_player!=null,"local project");
        Check(Edit.Layers.Any(l=>l.Card?.Art?.Preset=="chapter")&&Edit.Layers.Any(l=>l.Card?.Art?.Preset=="ink.arrow.gloss"),"reopen timed art");
        await SeekForReview();
        async Task SeekForReview()
        {
            Seek(153000);await Task.Delay(300);await Inspection.SaveAsync(_root,dir,"chapter",1180);
        }
        if(File.Exists(Path.Combine(dir,"reel.bench")))
        {
            Check(AppStorage.Home==Path.Combine(dir,"fixture-data"),"isolated workspace");
            var bundle=Directory.CreateDirectory(Path.Combine(dir,"demo")).FullName;
            var clean=await CollectProjectAsync(bundle,null,default);
            await ImportMany([clean],false);
            await wait(()=>Ready&&!_opening&&_player!=null,"collected edit");
            Check(_assets.Values.Any(v=>v.Keys.Count==2)&&Edit.Layers.Count==4,"collected artwork and input track");
            _exportSize=1;_exportKind=0;_exportRate=1;
            Check(RenderRate==30,"frame rate");
            TimeSpan90 marked=new(90000,294000);
            await PrepareRender(marked,false);
            Check(_readySlices.Count==1&&_plan.Length==3,"selective pre-render");
            await PrepareRender(marked,false,review:true);
            await wait(()=>_reviewing&&_position>95000,"cached movie playback");
            StopReview();ForgetReview();
            var progress=new DemoProgress();
            var result=await EditorMedia.Export(Edit,_assets,1080,30,bundle,"BaiCut · 图层与运镜",null,default,_tracks,
                status:progress,cache:CacheSettings);
            Check(progress.Message.Contains("复用 1/3"),"reuse manually prepared span");
            var output=await VideoAsset.Load(result);
            Check(output.HasAudio&&Math.Abs(output.Duration-Edit.Duration)<3200,"final reel audio and picture duration");
            Check(output.Width==1920&&output.Height==1080,"generated opening must not lower project resolution");
            await EditorMedia.ClearRenderCache(CacheSettings,false);
            string templateDir=Directory.CreateDirectory(Path.Combine(bundle,"模板")).FullName;
            foreach(var code in new[]{"chapter","ink.arrow.gloss","profile"})
            {
                var design=Edit.Layers.First(x=>x.Card?.Art?.Preset==code).Card!;
                var item=TitlePackage.From(design);
                var bytes=await Task.Run(()=>TitleLibrary.Exchange(item));
                Check(TitlePackage.Decode(bytes).Parts.Count==1,"interchange "+code);
                await File.WriteAllBytesAsync(Path.Combine(templateDir,item.Name+".dogsctitle"),bytes);
            }
            var templates=Directory.GetFiles(templateDir,"*.dogsctitle");
            await ImportDesigns(templates);
            Check(TitleLibrary.Entries().Count==3,"import personal titles");
            var group=new TitlePackage("开场组合",Edit.Layers.Where(l=>l.Card!=null).Select(l=>TitlePart.Capture(l,0)).ToArray());
            var owned=TitleLibrary.Save(group);
            Check(TitleLibrary.Read(owned).Parts.Count==3,"multi-part library");
            TitleLibrary.Archive(owned);
            Check(TitleLibrary.Entries().Count==3,"archive template");
            string html=Path.Combine(templateDir,"说明文字.dmhtml");
            await File.WriteAllTextAsync(html,"""
                <!doctype html>
                <html><head><meta charset="utf-8"><meta name="dogsc-duration" content="2.4">
                <title>BaiCut · 说明文字</title>
                <script type="application/json" id="dogsc-params">{"标题":"试试双击我","主色":"#ffda45"}</script>
                <style>body{margin:0;background:transparent}h1{position:absolute;left:50%;top:40%;color:var(--主色);transform:translate(-50%,-50%);animation:slide .45s ease .1s}</style>
                </head><body><h1 data-param="标题">试试双击我</h1><p data-split="chars" style="position:absolute;left:50%;top:57%;color:#ffffff;transform:translate(-50%,-50%)">BAICUT</p></body></html>
                """);
            Seek(0);await ImportMotion(html);
            Check(Edit.Layers.Any(x=>x.Card?.Title=="试试双击我"&&x.Length==216000),"Mac HTML parameters import");
            History(false);
            Check(Edit.Layers.Count==4,"undo HTML import");
            Program.Trace("Reel "+output.Width+"x"+output.Height+"  "+progress.Message+"  OK");
        }
        Program.Trace("Studio 35 complete · title group, GPU preview and reopen OK");
    }
}
#endif

using System.IO.Pipes;
using System.Reflection;
using System.Text.Json;
using BaiCut.Core;

namespace BaiCut.Intelligence.Tests;

public class ToolTests
{
    [Fact]
    public void ManualHasOnlyTheCurrentProductVersionAndExplainsPacketExport()
    {
        var version = typeof(StudioTools).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];
        var guide = StudioTools.HelpFor("使用说明");
        Assert.StartsWith($"BaiCut {version}  ·  Windows 11 x64\n", guide);
        Assert.Single(guide.Split('\n'), line => line.Contains("Windows 11 x64", StringComparison.Ordinal));
        Assert.Contains("独立解码", StudioTools.HelpFor("原画快剪"));
    }

    [Fact]
    public async Task NamedMarkerRangeStaysInTheDraftUntilOneUndoableCommit()
    {
        var session=new EditSession(Guid.NewGuid(),900000);
        var tools=new StudioTools(new(session),0,new())
        {
            Analyze=(_,_,_)=>throw new NotSupportedException(), Render=(_,_,_,_,_,_)=>throw new NotSupportedException(),
            Sources=_=>[],Clicks=_=>[],Marks=_=>[],DraftMarkers=true
        };
        var revision=tools.Draft.Revision;
        await Run(tools,"marker_add",new {revision,start=1.5,end=3.5,name="复核口播"});
        Assert.NotEqual(revision,tools.Draft.Revision);
        Assert.Empty(session.Current.Markers.Items);
        var reply=JsonSerializer.SerializeToElement(await Run(tools,"marker_list",new {}));
        var mark=Assert.Single(reply.GetProperty("markers").EnumerateArray());
        Assert.Equal(3.5,mark.GetProperty("end").GetDouble());
        Assert.Equal("复核口播",mark.GetProperty("name").GetString());
        Assert.True(tools.Draft.Commit(session));
        Assert.Equal(180000,Assert.Single(session.Current.Markers.Items).Duration);
        Assert.True(session.Undo());
        Assert.Empty(session.Current.Markers.Items);
    }

    [Theory]
    [InlineData("字幕按钮在哪", "自动识别字幕")]
    [InlineData("如何添加音效", "鼠标点击声")]
    [InlineData("怎么查看录制引导", "重看录制条引导")]
    [InlineData("导出偏好", "分辨率上限")]
    [InlineData("where is the caption panel", "Ctrl+J")]
    [InlineData(null, "重看剪辑台引导")]
    public void ProductQuestionsReadShippedInstructions(string? topic, string expected)
    {
        string text = StudioTools.HelpFor(topic);
        Assert.Contains(expected, text);
        Assert.DoesNotContain("专项规范", text);
        if (topic == "导出偏好") Assert.DoesNotContain("Qwen3", text);
    }

    [Theory]
    [InlineData("去口播停顿", "audio_preview_cuts")]
    [InlineData("字幕校对", "subtitles_update_text")]
    [InlineData("字幕动效", "html_create")]
    [InlineData("音效", "clickSounds")]
    [InlineData("motion packaging", "template_read")]
    public void EditingTopicsSelectTheSpecialistWorkflow(string topic, string tool) =>
        Assert.Contains(tool, StudioTools.HelpFor(topic));

    [Fact]
    public async Task ImportedMediaCanBePlacedAndSplitByBlackWithoutChangingTheOriginal()
    {
        var source = new EditSession(Guid.NewGuid(), 900000);
        source.SetDialogue(new([new(Guid.NewGuid(), 90000,270000,"演示")]));
        var original = source.Current;
        var layers = new List<StudioLayerAsset>();
        var tools = new StudioTools(new(source),0,new())
        {
            Analyze = (_,_,_) => throw new NotSupportedException(), Sources = _ => [], Clicks = _ => [], Marks = _ => [],
            Render = (_,_,_,_,_,_) => throw new NotSupportedException(),
            LayerMedia = () => layers,
            AcquireMedia = (name,data,ct) =>
            {
                var item = new StudioLayerAsset(Guid.NewGuid(),LayerType.Photo,long.MaxValue);
                layers.Add(item); return Task.FromResult(item);
            },
            Black = (ticks,ct) => Task.FromResult(new RenderedSource(Guid.NewGuid(),ticks))
        };
        await Run(tools,"media_import",new { kind = "image" });
        await Run(tools,"timeline_add_sticker",new {revision=tools.Draft.Revision,mediaIndex=1,start=1,end=3,x=.5,y=.5,width=.4});
        await Run(tools,"timeline_insert_black",new {revision=tools.Draft.Revision,start=2,duration=1});
        var state=tools.Draft.State;
        Assert.Same(original,source.Current);
        Assert.Equal(990000,state.Duration);
        Assert.Equal(3,state.Clips.Count);
        Assert.Equal(2,state.Layers.Count);
        Assert.Equal(270000,state.Layers[1].Start);
        Assert.Equal(40,state.Layers[0].Scale);
        Assert.All(state.Layers,x => Assert.Equal(layers[0].MediaId,x.MediaId));
        Assert.Null(state.Dialogue.At(220000));
        Assert.True(tools.Draft.Commit(source));
        source.Undo();
        Assert.Same(original,source.Current);
    }

    public static StudioTools Sample()
    {
        var initial = new EditSession(Guid.NewGuid(), 900000);
        return new(new(initial), 0, new())
        {
            Analyze = (s, words, cancel) => Task.FromResult(new StudioSpeech(new(s.Duration, [new(90000, 180000), new(270000, 630000)], -45),
                [new(Guid.NewGuid(), 90000, 180000, "开场"), new(Guid.NewGuid(), 270000, 630000, "演示")])),
            Sources = _ => [],
            Clicks = _ => [],
            Marks = _ => [270000],
            HasSound = true,
            Render = (_, _, _, _, _, _) => Task.FromResult(new RenderedSource(Guid.NewGuid(), 900000))
        };
    }
    private static Task<object> Run(StudioTools tools, string name, object input) => tools.Call(name, JsonSerializer.SerializeToElement(input), CancellationToken.None);

    [Fact]
    public async Task ToolsCanChooseRecognizedWordRangesAndPinTheTranscript()
    {
        var session = new EditSession(Guid.NewGuid(), 900000);
        var initial = Sample();
        var speech = new StudioSpeech(new(900000, [new(90000, 270000)], -40), [new(Guid.NewGuid(), 90000, 270000, "手动剪辑。")])
        {
            Words = [new(90000, 165000, "手动"), new(175000, 270000, "剪辑。")]
        };
        var tools = new StudioTools(new(session), 0, new())
        {
            Analyze = (_, _, _) => Task.FromResult(speech),
            HasSound = true,
            Sources = initial.Sources,
            Clicks = _ => [],
            Marks = _ => [],
            Render = initial.Render
        };
        var read = JsonSerializer.SerializeToElement(await Run(tools, "audio_transcribe", new { fromWord = 1 }));
        var analysis = read.GetProperty("analysisId").GetString();
        Assert.Equal("剪辑。", read.GetProperty("words")[0].GetProperty("t").GetString());
        await Run(tools, "subtitles_set_from_words", new { revision = tools.Draft.Revision, analysisId = analysis, cues = new[] { new { from = 1, to = 1, secondary = "Edit." } } });
        var cue = Assert.Single(tools.Draft.State.Dialogue.Cues);
        Assert.Equal(175000, cue.Start);
        Assert.Equal("剪辑。", cue.Text);
        Assert.Equal("Edit.", cue.Secondary);
        await Run(tools, "timeline_cut", new { revision = tools.Draft.Revision, ranges = new[] { new { start = 0, end = .5 } } });
        await Assert.ThrowsAsync<InvalidOperationException>(() => Run(tools, "audio_transcribe", new { analysisId = analysis }));
    }

    [Fact]
    public async Task MarkerAddWordRangeCutAndPointerFeelToolsWork()
    {
        var session = new EditSession(Guid.NewGuid(), 900000);
        var marks = new List<(long At, string Note)>();
        var speech = new StudioSpeech(new(900000, [new(90000, 180000), new(360000, 540000)], -40),
            [new(Guid.NewGuid(), 90000, 180000, "口误"), new(Guid.NewGuid(), 360000, 540000, "正文")])
        {
            Words = [new(90000, 180000, "口误"), new(360000, 540000, "正文")]
        };
        var tools = new StudioTools(new(session), 0, new())
        {
            Analyze = (_, _, _) => Task.FromResult(speech),
            HasSound = true,
            PointerAvailable = _ => true,
            Sources = _ => [],
            Clicks = _ => [],
            Marks = _ => marks.Select(m => m.At),
            AddMark = (at, note) => marks.Add((at, note)),
            Render = (_, _, _, _, _, _) => Task.FromResult(new RenderedSource(Guid.NewGuid(), 900000))
        };
        await Run(tools, "marker_add", new { revision = tools.Draft.Revision, start = 2.0, name = "复核点" });
        Assert.Single(marks);
        Assert.Equal(180000, marks[0].At);
        Assert.Equal("复核点", marks[0].Note);

        await Run(tools, "pointer_update", new { revision = tools.Draft.Revision, n = 1, mode = "clicks", feel = "snappy", easing = "quintic", percent = 190 });
        Assert.Equal(LensFeel.Snappy, tools.Draft.State.Clips[0].Pointer?.Feel);
        Assert.Equal(LensEasing.Quintic, tools.Draft.State.Clips[0].Pointer?.Easing);

        var read = JsonSerializer.SerializeToElement(await Run(tools, "audio_transcribe", new { }));
        var analysis = read.GetProperty("analysisId").GetString();
        var preview = JsonSerializer.SerializeToElement(await Run(tools, "audio_preview_cuts",
            new { analysisId = analysis, wordRanges = new[] { new { from = 0, to = 0 } } }));
        Assert.Equal(9.0, preview.GetProperty("seconds").GetDouble(), 2);
        var cut = JsonSerializer.SerializeToElement(await Run(tools, "timeline_cut",
            new { revision = tools.Draft.Revision, analysisId = analysis, wordRanges = new[] { new { from = 0, to = 0 } } }));
        Assert.True(cut.GetProperty("changed").GetBoolean());
        Assert.Equal(810000, tools.Draft.State.Duration);
    }

    [Fact]
    public void LocalLanguageModelResolvesFirstValidCandidateAndSkipsSmallFiles()
    {
        var dir = Path.Combine(Path.GetTempPath(), "baicut-model-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var missing = Path.Combine(dir, "missing.gguf");
            var tiny = Path.Combine(dir, "tiny.gguf");
            File.WriteAllBytes(tiny, [1, 2, 3]);
            Assert.Null(LocalLanguageModel.ResolveFrom(missing, tiny));
            var valid = Path.Combine(dir, "valid.gguf");
            using (var fs = File.Create(valid)) fs.SetLength(10_500_000);
            Assert.Equal(Path.GetFullPath(valid), LocalLanguageModel.ResolveFrom(missing, tiny, valid));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task CanRefineQuietCaptionEdgesWithoutRewritingWords()
    {
        var tools = Sample();
        await Run(tools, "subtitles_set", new { revision = tools.Draft.Revision, cues = new[] { new { start = 0, end = 2.5, text = "测试", second = "Test" } } });
        await Run(tools, "subtitles_align_to_speech", new { revision = tools.Draft.Revision });
        var cue = Assert.Single(tools.Draft.State.Dialogue.Cues);
        Assert.Equal("Test", cue.Secondary);
        Assert.InRange(cue.Start, 85000, 90000);
        Assert.InRange(cue.End, 180000, 185000);
    }

    [Fact]
    public void CodexModelMenuOnlyUsesVisibleCatalogEntriesAndDoesNotOverrideCustomSettings()
    {
        var options = CodexCatalog.Read("""{"models":[{"slug":"gpt-6-luna","visibility":"list"},{"slug":"private","visibility":"hide"},{"slug":"extra","visibility":"list","supported_in_api":false},{"slug":"with space"}]}""");
        Assert.Equal(["gpt-6-luna"], options);
        Assert.Equal("Codex · GPT-6-Luna", CodexCatalog.Label(new(Engine.Codex, "gpt-6-luna")));
        Assert.Equal("Codex · custom", CodexCatalog.Label(new(Engine.Codex, "custom")));
    }

    [Fact]
    public async Task ToolsReadBackTheNewRevisionBeforeEditingSubtitles()
    {
        var tools = Sample();
        var rev = tools.Draft.Revision;
        await Run(tools, "audio_transcribe", new { });
        Assert.False(tools.Draft.Changed);
        await Run(tools, "subtitles_set_from_words", new { revision = rev });
        var preview = await Run(tools, "audio_preview_cuts", new { ranges = new[] { new { start = 0, end = 2.5 } } });
        Assert.Contains("7.5", AssistantLanguage.Serialize(preview));
        await Run(tools, "timeline_cut", new { revision = tools.Draft.Revision, ranges = new[] { new { start = 0, end = 2.5 } } });
        await Assert.ThrowsAsync<InvalidOperationException>(() => Run(tools, "subtitles_style", new { revision = rev, bold = false }));
        await Run(tools, "subtitles_update_text", new { revision = tools.Draft.Revision, items = new[] { new { n = 1, second = "Demo" } } });
        var cue = Assert.Single(tools.Draft.State.Dialogue.Cues);
        Assert.Equal(45000, cue.Start);
        Assert.Equal("演示", cue.Text);
        Assert.Equal("Demo", cue.Secondary);
        Assert.Equal(675000, tools.Draft.State.Duration);
    }

    [Fact]
    public void OfflineModelSelectsAudioEvidenceAndTranslationInOneTurn()
    {
        var state = Sample().Draft.State;
        var intro = EditProposal.Cut(new(0, 85000), "片头准备", EvidenceKind.Intro);
        var hesitation = EditProposal.Cut(new(350000, 400000), "停顿");
        var answer = ModelChoices.Read("""
          {"message":"保留中间停顿","edits":[{"op":"candidate","n":1},{"op":"translate","text":"德语"},{"op":"scene","n":5}]}
          """, state, [intro, hesitation]);
        Assert.Equal("德语", answer.Translation);
        Assert.Equal(2, answer.Plan.Changes.Count);
        Assert.Contains(intro, answer.Plan.Changes);
        Assert.DoesNotContain(hesitation, answer.Plan.Changes);
    }

    [Fact]
    public void ModelDecidesWhichEvidenceToUse()
    {
        var state = Sample().Draft.State;
        var intro = EditProposal.Cut(new(0, 85000), "片头准备", EvidenceKind.Intro);
        var repeat = EditProposal.Cut(new(100000, 200000), "前一次重录", EvidenceKind.Retake);
        var pause = EditProposal.Cut(new(250000, 300000), "压缩停顿", EvidenceKind.Pause);
        var output = ModelChoices.Read("""
          {"message":"已规划","edits":[{"op":"intro"},{"op":"retakes"},{"op":"translate","text":"英语"}]}
          """, state, [intro, repeat, pause]);
        Assert.Equal("英语", output.Translation);
        Assert.Equal(new[] { intro, repeat }, output.Plan.Changes);
    }

    [Theory]
    [InlineData("timeline_cut", "{\"ranges\":[{\"start\":0,\"end\":10}]}")]
    [InlineData("timeline_cut", "{\"ranges\":[{\"start\":0,\"end\":900}]}")]
    [InlineData("settings_set", "{\"padding\":100}")]
    [InlineData("timeline_update", "{\"edits\":[{\"op\":\"other\"}]}")]
    [InlineData("subtitles_set", "{\"cues\":[{\"start\":0,\"end\":11,\"text\":\"bad\"}]}")]
    public async Task BadEditsDoNotAdvanceTheWorkingCut(string name, string request)
    {
        var tools = Sample();
        var data = JsonSerializer.Deserialize<Dictionary<string, object>>(request)!;
        data["revision"] = tools.Draft.Revision;
        await Assert.ThrowsAnyAsync<Exception>(() => Run(tools, name, data));
        Assert.False(tools.Draft.Changed);
    }

    [Fact]
    public async Task AgentCanAdjustTheNativeCameraWithNoTranscoding()
    {
        var initial = new EditSession(Guid.NewGuid(), 900000, new PointerLook());
        var draft = new AgentDraft(initial);
        var tools = new StudioTools(draft, 0, new())
        {
            Analyze = Sample().Analyze,
            Render = (_, _, _, _, _, _) => throw new Exception("No clip render expected."),
            Sources = _ => [],
            Clicks = _ => [],
            Marks = _ => [],
            PointerAvailable = _ => true,
            LockCaptions = true
        };
        await Run(tools, "pointer_update", new { revision = draft.Revision, n = 1, mode = "continuous", percent = 180, transitionMs = 400, clicks = false, feedback = "pulse", shape = "dot", press = false, ringSize = 120 });
        var look = draft.State.Clips[0].Pointer!;
        Assert.Equal(LensMode.Continuous, look.Mode);
        Assert.Equal(180, look.Percent);
        Assert.Equal(400, look.TransitionMs);
        Assert.False(look.Rings);
        Assert.False(look.Press);
        Assert.Equal(120, look.RingSize);
        Assert.Equal(CursorShape.Dot, look.Shape);
        Assert.Equal(ClickFeedback.Pulse, look.Feedback);
        Assert.True(draft.Commit(initial));
        Assert.True(initial.Undo());
        Assert.Equal(160, initial.Selection.Pointer!.Percent);
    }

    [Fact]
    public async Task AiCanCreateAndReEditMotionInARevision()
    {
        var tools = Sample();
        await Run(tools, "html_create", new { revision = tools.Draft.Revision, start = .5, end = 3.5, title = "收藏相册", badge = "01", detail = "保留一张" });
        var original = Assert.Single(tools.Draft.State.Layers);
        Assert.Equal(45000, original.Start);
        Assert.Equal("收藏相册", original.Card!.Title);
        await Run(tools, "html_update", new { revision = tools.Draft.Revision, n = 1, title = "新建相册", intro = "Pop" });
        var info = await Run(tools, "html_preview", new { n = 1 });
        Assert.Contains("新建相册", AssistantLanguage.Serialize(info));
        Assert.Equal(CardIntro.Pop, tools.Draft.State.Layers[0].Card!.Intro);
        Assert.Equal("01", tools.Draft.State.Layers[0].Card!.Badge);
        Assert.True(tools.Draft.State.SamePlaybackAs(tools.Draft.Basis));
    }

    [Fact]
    public async Task SettingsToolUpdatesFrameVignetteAndInteractionSounds()
    {
        var tools = Sample();
        await Run(tools, "settings_set", new
        {
            revision = tools.Draft.Revision,
            frame = "browser_dark",
            vignette = 42,
            motionSounds = true,
            clickSounds = true,
            motionVoice = "soft",
            clickVoice = "trackpad",
            motionVolume = 60,
            clickVolume = 35
        });
        var read = JsonSerializer.SerializeToElement(await Run(tools, "settings_get", new { }));
        Assert.Equal("browserdark", read.GetProperty("frame").GetString());
        Assert.Equal(42, read.GetProperty("vignette").GetInt32());
        Assert.True(tools.Draft.State.Sounds.MotionEnabled);
        Assert.True(tools.Draft.State.Sounds.ClickEnabled);
        Assert.Equal(MotionSoundVoice.Soft, tools.Draft.State.Sounds.MotionVoice);
        Assert.Equal(ClickSoundVoice.Trackpad, tools.Draft.State.Sounds.ClickVoice);
        Assert.Equal(60, tools.Draft.State.Sounds.MotionVolume);
        Assert.Equal(35, tools.Draft.State.Sounds.ClickVolume);

        await Run(tools, "settings_set", new { revision = tools.Draft.Revision, frameText = "docs.baicut.app", exposure = 12, contrast = 15, saturation = -20, depth = 35, focusAngle = -20, texture = "crt", textureStrength = 63, scanlines = 34, cropLeft = 0.05, cropRight = 0.05, keysEnabled = true, keysScale = 115, keysOpacity = 90 });
        var graded = JsonSerializer.SerializeToElement(await Run(tools, "settings_get", new { }));
        Assert.Equal("docs.baicut.app", graded.GetProperty("frameText").GetString());
        Assert.Equal(12, graded.GetProperty("exposure").GetInt32());
        Assert.Equal(15, graded.GetProperty("contrast").GetInt32());
        Assert.Equal(-20, graded.GetProperty("saturation").GetInt32());
        Assert.Equal(35, graded.GetProperty("depth").GetInt32());
        Assert.Equal("crt", graded.GetProperty("texture").GetString());
        Assert.Equal(63, graded.GetProperty("textureStrength").GetInt32());
        Assert.Equal(34, graded.GetProperty("scanlines").GetInt32());
        Assert.Equal(-20, graded.GetProperty("focusAngle").GetInt32());
        Assert.Equal(0.05, graded.GetProperty("cropLeft").GetDouble(), 3);
        Assert.True(tools.Draft.State.Keys.Enabled);
        Assert.Equal(115, tools.Draft.State.Keys.Scale);
        Assert.Equal(90, tools.Draft.State.Keys.Opacity);
        await Run(tools,"motion3d_add",new { revision=tools.Draft.Revision,start=0.1,end=0.5,rotationY=-24,scale=.85,motionBlur=.5 });
        var shot=Assert.Single(tools.Draft.State.Clips[0].Spatial!);
        Assert.Equal(-24,shot.Yaw);
        Assert.Equal(85,shot.Scale);
        Assert.Equal(50,shot.Shutter);
        await Run(tools,"zoom_add",new {revision=tools.Draft.Revision,start=.1,end=.6,value=175,pace="slowPush"});
        var authored=Assert.Single(tools.Draft.State.Clips[0].Pointer!.Moves!);
        Assert.Equal(ZoomPace.SlowPush,authored.Pace);
        Assert.Equal(175,authored.Percent);
        await Run(tools,"highlight_add",new { revision=tools.Draft.Revision,start=.12,end=.38,x=.1,y=.2,width=.3,height=.5,style="cover" });
        var mask=Assert.Single(tools.Draft.State.Clips[0].Regions!);
        Assert.Equal(RegionKind.Cover,mask.Kind);
        Assert.Equal(.1,mask.X,5);
        Assert.Equal(23400,mask.End-mask.Start);
        await Run(tools,"highlight_add",new { revision=tools.Draft.Revision,n=1,x=.99,y=0,blur=true });
        Assert.Contains(tools.Draft.State.Clips[0].Regions!,r=>r.Kind==RegionKind.Blur && r.Y==0 && r.X+r.Width<=1);
    }

    [Fact]
    public async Task MarkerListAppendRangeAndAddOverlayToolsWork()
    {
        var srcId = Guid.NewGuid();
        var photoId = Guid.NewGuid();
        var session = new EditSession(srcId, 900_000);
        var tools = new StudioTools(new(session), 0, new())
        {
            Analyze = Sample().Analyze,
            Render = Sample().Render,
            Sources = _ => [new StudioSource(srcId, 1280, 720, 30, false) { Duration = 900_000 }],
            LayerMedia = () => [new StudioLayerAsset(photoId, LayerType.Photo, long.MaxValue)],
            Clicks = _ => [],
            Marks = _ => [450_000, 180_000]
        };
        var marks = JsonSerializer.SerializeToElement(await Run(tools, "marker_list", new { }));
        Assert.Equal(2, marks.GetProperty("markers").GetArrayLength());
        Assert.Equal(2.0, marks.GetProperty("markers")[0].GetProperty("time").GetDouble(), 2);

        await Run(tools, "media_append_range", new { revision = tools.Draft.Revision, mediaIndex = 1, start = 2.0, end = 5.0 });
        Assert.Equal(2, tools.Draft.State.Clips.Count);
        Assert.Equal(1_170_000, tools.Draft.State.Duration);

        await Run(tools, "timeline_add_overlay", new { revision = tools.Draft.Revision, kind = "photo", mediaIndex = 1, start = 1.0, duration = 2.5, scale = 35, left = 80, top = 20, opacity = 90 });
        var layer = Assert.Single(tools.Draft.State.Layers);
        Assert.Equal(photoId, layer.MediaId);
        Assert.Equal(35, layer.Scale);
        Assert.Equal(80, layer.Left);
        Assert.Equal(20, layer.Top);
        Assert.Equal(90, layer.Opacity);
    }

    [Fact]
    public void GlossaryPreservesOriginalSubtitlesAndUpdatesModelContext()
    {
        var line = new CaptionCue(Guid.NewGuid(), 0, 90000, "库存宝入门");
        var r = AssistantLanguage.Translate([line], 0, 1, "英语", "库存宝=PocketStock，入库");
        Assert.Contains("PocketStock", r.Input);
        Assert.Equal("库存宝入门", line.Text);
    }

    [Fact]
    public async Task BridgeAcceptsAnMcpConversationOverCurrentUserOnlyPipe()
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var tools = Sample();
        await using var bridge = new EditorBridge(tools.Call, stop.Token);
        using var client = new NamedPipeClientStream(".", "BaiCut-" + bridge.Id, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await client.ConnectAsync(stop.Token);
        using var send = new StreamWriter(client) { AutoFlush = true };
        using var read = new StreamReader(client, leaveOpen: true);
        async Task<JsonElement> Request(int id, string method, object input)
        {
            await send.WriteLineAsync(AssistantLanguage.Serialize(new { jsonrpc = "2.0", id, method, @params = input }));
            string? line = await read.ReadLineAsync(stop.Token);
            return JsonSerializer.Deserialize<JsonElement>(line!).GetProperty("result");
        }
        var ready = await Request(1, "initialize", new { protocolVersion = "2025-06-18" });
        Assert.Equal("baicut", ready.GetProperty("serverInfo").GetProperty("name").GetString());
        await send.WriteLineAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");
        var list = await Request(2, "tools/list", new { });
        Assert.Equal(StudioTools.Catalog.Count, list.GetProperty("tools").GetArrayLength());
        var result = await Request(3, "tools/call", new { name = "timeline_get" });
        Assert.Contains("markers", result.ToString());
        var bad = await Request(4, "tools/call", new { name = "settings_set", arguments = new { revision = "stale", aspect = 3 } });
        Assert.True(bad.GetProperty("isError").GetBoolean());
        Assert.False(tools.Draft.Changed);
    }

    [Fact]
    public void AgentCliReplyParsesCodexAndClaudeStreamsAndDeduplicatesFinalText()
    {
        var codex = new AgentCliReply();
        var (a1, b1) = codex.ConsumeCodex(JsonSerializer.SerializeToElement(new
        {
            type = "item.started",
            item = new { type = "mcp_tool_call", tool = "mcp__baicut__audio_analyze_edits" }
        }));
        Assert.Equal(AgentActivityKind.Tool, a1!.Kind);
        Assert.Equal("正在分析语音与停顿", a1.Title);
        Assert.Null(b1);

        var (a2, _) = codex.ConsumeCodex(JsonSerializer.SerializeToElement(new
        {
            type = "item.completed",
            item = new { type = "reasoning", summary = new[] { new { type = "summary_text", text = "核对第 2 段重录" } } }
        }));
        Assert.Equal(AgentActivityKind.Thinking, a2!.Kind);
        Assert.Equal("核对第 2 段重录", a2.Summary);

        var (_, msg) = codex.ConsumeCodex(JsonSerializer.SerializeToElement(new
        {
            type = "item.completed",
            item = new { type = "agent_message", text = "已剪去重复句。" }
        }));
        Assert.Equal("已剪去重复句。", msg);
        codex.ConsumeCodex(JsonSerializer.SerializeToElement(new { type = "turn.completed" }));
        var done = codex.Finish(0, "已剪去重复句。");
        Assert.True(done.Succeeded);
        Assert.Null(done.AdditionalText);

        var claude = new AgentCliReply();
        var (ca, _) = claude.ConsumeClaude(JsonSerializer.SerializeToElement(new
        {
            type = "stream_event",
            @event = new { delta = new { text = "正在整理字幕" } }
        }));
        Assert.Equal(AgentActivityKind.Writing, ca!.Kind);
        Assert.Equal("正在整理字幕", ca.Summary);
        var (_, cblocks) = claude.ConsumeClaude(JsonSerializer.SerializeToElement(new
        {
            type = "assistant",
            message = new { content = new[] { new { type = "text", text = "字幕已完成。" } } }
        }));
        Assert.Single(cblocks);
        Assert.Equal("字幕已完成。", cblocks[0]);
        claude.ConsumeClaude(JsonSerializer.SerializeToElement(new { type = "result", is_error = false, result = "字幕已完成。" }));
        var cdone = claude.Finish(0);
        Assert.True(cdone.Succeeded);
        Assert.Null(cdone.AdditionalText);
    }

    [Fact]
    public void CodexCatalogReadsEntriesEffortsAndLabels()
    {
        string json = """
            {"models":[
              {"slug":"gpt-5.4","display_name":"GPT-5.4","description":"Fast","visibility":"list","supported_in_api":true,"default_reasoning_level":"medium","supported_reasoning_levels":[{"effort":"low"},{"effort":"medium"},{"effort":"high"}]},
              {"slug":"gpt-6-luna","display_name":"GPT-6-Luna","description":"Luna","visibility":"list","supported_in_api":true,"default_reasoning_level":"high","supported_reasoning_levels":["medium","high","xhigh"]}
            ]}
            """;
        var entries = CodexCatalog.ReadEntries(json);
        Assert.Equal(2, entries.Length);
        Assert.Equal(CodexCatalog.Luna, entries[0].Slug);
        Assert.Equal("high", entries[0].DefaultEffort);
        Assert.Equal(["medium", "high", "xhigh"], entries[0].Efforts);
        Assert.Equal("Codex · GPT-6-Luna · 高", CodexCatalog.Label(new ModelOptions(Engine.Codex, CodexCatalog.Luna, Effort: "high")));
        Assert.Equal("Claude · Sonnet · 中", CodexCatalog.Label(new ModelOptions(Engine.Claude, "sonnet", Effort: "medium")));
        Assert.Equal("极高", CodexCatalog.EffortLabel("xhigh"));
        Assert.Equal(3, CodexCatalog.ClaudeModels.Length);
    }

    [Fact]
    public async Task HelpTopicsPausesTightenAndSnapshotToolsWork()
    {
        var session = new EditSession(Guid.NewGuid(), 900_000);
        var evidence = new SpeechEvidence(900_000, [new TimeSpan90(90_000, 180_000), new TimeSpan90(270_000, 450_000)], -40);
        SpeechWord[] words = [new(90_000, 180_000, "大家好"), new(270_000, 450_000, "欢迎")];
        var tools = new StudioTools(new(session), 0, new())
        {
            HasSound = true,
            Analyze = (_, _, _) => Task.FromResult(new StudioSpeech(evidence, [new CaptionCue(Guid.NewGuid(), 90_000, 180_000, "大家好"), new CaptionCue(Guid.NewGuid(), 270_000, 450_000, "欢迎")]) { Words = words }),
            Render = Sample().Render,
            Sources = _ => [],
            Clicks = _ => [],
            Marks = _ => [],
            Snapshot = (_, t, maxDim, _) => Task.FromResult(new CanvasSnapshotResult($"snap-{t}-{maxDim}.png", 640, 360))
        };

        var speechHelp = JsonSerializer.SerializeToElement(await Run(tools, "app_help", new { topic = "口播剪辑" }));
        Assert.Contains("audio_preview_cuts", speechHelp.GetProperty("help").GetString());
        var subHelp = JsonSerializer.SerializeToElement(await Run(tools, "app_help", new { topic = "字幕" }));
        Assert.Contains("忠实口语", subHelp.GetProperty("help").GetString());

        var reviewMulti = JsonSerializer.SerializeToElement(await Run(tools, "canvas_review", new { times = new[] { 0.5, 2.0, 4.0 } }));
        Assert.Equal(3, reviewMulti.GetProperty("frames").GetArrayLength());

        var snap = JsonSerializer.SerializeToElement(await Run(tools, "canvas_snapshot", new { time = 1.0, maxDimension = 800 }));
        Assert.True(snap.GetProperty("available").GetBoolean());
        Assert.Equal(640, snap.GetProperty("width").GetInt32());

        var analysis = JsonSerializer.SerializeToElement(await Run(tools, "audio_analyze_edits", new { includeWords = true }));
        string analysisId = analysis.GetProperty("analysisId").GetString()!;
        Assert.Equal(3, analysis.GetProperty("pauses").GetArrayLength());
        Assert.Equal(3, analysis.GetProperty("programPauseSummary").GetProperty("totalPauses").GetInt32());
        Assert.Equal(2, analysis.GetProperty("words").GetArrayLength());

        var preview = JsonSerializer.SerializeToElement(await Run(tools, "audio_preview_cuts", new
        {
            analysisId,
            tightenPausesIn = new[] { new { start = 1.5, end = 3.5 } }
        }));
        Assert.True(preview.GetProperty("seconds").GetDouble() < 10.0);
        Assert.Contains("大家好", preview.GetProperty("retained").GetString());

        var cutRes = JsonSerializer.SerializeToElement(await Run(tools, "timeline_cut", new
        {
            revision = tools.Draft.Revision,
            analysisId,
            pauses = new[] { new { id = 2, keep = 0.08 } }
        }));
        Assert.True(cutRes.GetProperty("changed").GetBoolean());
        Assert.Equal(46, StudioTools.Catalog.Count);
    }
}

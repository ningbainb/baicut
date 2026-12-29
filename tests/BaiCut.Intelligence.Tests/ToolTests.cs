using System.IO.Pipes;
using System.Text.Json;
using BaiCut.Core;

namespace BaiCut.Intelligence.Tests;

public class ToolTests
{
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
}

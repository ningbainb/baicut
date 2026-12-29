namespace BaiCut.Core.Tests;

public class PlanTests
{
    private static EditSession Session()
    {
        var e = new EditSession(Guid.NewGuid(), 900000);
        e.SetDialogue(new([new(Guid.NewGuid(), 9000, 135000, "开场"), new(Guid.NewGuid(), 153000, 270000, "口误"), new(Guid.NewGuid(), 423000, 702000, "结尾")]));
        return e;
    }

    [Fact]
    public void PlanIsPreviewedThenCommitsTogetherAndSupportsOneStepUndo()
    {
        var s = Session();
        var before = s.Current;
        var actions = EditProposal.Parse("""
            {"message":"删去重录，补上英文","edits":[{"op":"remove","n":2},{"op":"caption","n":3,"second":"Ending"},{"op":"cut","from":8,"to":10},{"op":"scene","n":2},{"op":"title","text":"演示","from":0,"to":1}]}
            """, before);
        var draft = actions.Build(s);
        Assert.Same(before, s.Current);
        Assert.Equal(603000, draft.Current.Duration);
        Assert.Equal("Ending", draft.Current.Dialogue.Cues.Last().Secondary);
        Assert.Equal(2, draft.Current.Dialogue.Cues.Count);
        Assert.Equal("演示", draft.Current.Clips[0].Caption?.Value);
        Assert.True(s.CommitDraft(before, draft));
        Assert.True(s.Undo());
        Assert.Same(before, s.Current);
    }

    [Theory]
    [InlineData("""{"edits":[{"op":"run","text":"unknown"}]}""")]
    [InlineData("""{"edits":[{"op":"cut","from":-2,"to":6}]}""")]
    [InlineData("""{"edits":[{"op":"cut","from":2,"to":50}]}""")]
    [InlineData("""{"edits":[{"op":"remove","n":-9}]}""")]
    [InlineData("""{"edits":[{"op":"remove","n":4}]}""")]
    [InlineData("""{"edits":[{"op":"caption","n":1,"text":"ok","path":"unrelated"}]}""")]
    public void UntrustedInstructionsCannotModifyTimeline(string json)
    {
        var s = Session();
        var state = s.Current;
        Assert.Throws<InvalidDataException>(() => EditProposal.Parse(json, state));
        Assert.Same(state, s.Current);
    }

    [Fact]
    public void ModelCanComposeAnyValidatedChangesWithoutMatchingAKeyword()
    {
        var s = Session();
        var original = s.Current;
        var turn = new AgentDraft(s);
        var revision = turn.Revision;
        var edit = EditProposal.Parse("""
            {"edits":[{"op":"scene","n":3},{"op":"style","value":6},{"op":"remove","n":2}]}
            """, turn.State);
        turn.Apply(revision, edit);
        Assert.NotEqual(revision, turn.Revision);
        Assert.Equal(2, turn.State.Dialogue.Cues.Count);
        Assert.Equal(6, turn.State.Dialogue.Style.FontPercent);
        Assert.Equal(3, turn.Activity.Count);
        Assert.Same(original, s.Current);
        var translate = EditProposal.Parse("""{"edits":[{"op":"caption","n":2,"second":"Ending"}]}""", turn.State);
        Assert.Throws<InvalidOperationException>(() => turn.Apply(revision, translate));
        turn.Apply(turn.Revision, translate);
        Assert.True(turn.Commit(s));
        Assert.Equal("Ending", s.Current.Dialogue.Cues[1].Secondary);
        Assert.True(s.Undo());
        Assert.Same(original, s.Current);
    }

    [Fact]
    public void ToolFailureAndUserEditsAreIsolated()
    {
        var s = Session();
        var turn = new AgentDraft(s);
        var previous = turn.State;
        var bad = EditProposal.Parse("""{"edits":[{"op":"scene","n":2},{"op":"cut","from":0,"to":10}]}""", turn.State);
        Assert.Throws<InvalidOperationException>(() => turn.Apply(turn.Revision, bad));
        Assert.Same(previous, turn.State);
        Assert.Empty(turn.Activity);
        var valid = EditProposal.Parse("""{"edits":[{"op":"scene","n":5}]}""", turn.State);
        turn.Apply(turn.Revision, valid);
        s.Split(280000);
        var changed = s.Current;
        Assert.False(turn.Commit(s));
        Assert.Same(changed, s.Current);
    }

    [Fact]
    public void CandidateCutsAreEvidenceNotDecisions()
    {
        var s = Session();
        var speech = new SpeechEvidence(900000, [new(90000, 185000), new(288000, 440000), new(600000, 790000)], -45);
        var candidates = ReviewEdits.Clean(s.Current, speech, new(), true, false);
        Assert.Equal(4, candidates.Changes.Count);
        var turn = new AgentDraft(s);
        Assert.False(turn.Commit(s));
        var apply = new EditProposal(turn.State, "", candidates.Changes.Take(1));
        turn.Apply(turn.Revision, apply);
        Assert.True(turn.Commit(s));
        Assert.Equal(900000 - 78300, s.Current.Duration);
    }

    [Fact]
    public void RemovingARetakeAlsoJoinsSelectedBreathPads()
    {
        var s = Session();
        var pause = EditProposal.Cut(new(135000, 146000), "停顿", EvidenceKind.Pause);
        var again = EditProposal.Cut(new(153000, 270000), "重录", EvidenceKind.Retake);
        var rest = EditProposal.Cut(new(281000, 395000), "停顿", EvidenceKind.Pause);
        var plan = new EditProposal(s.Current, "", [pause, again, rest]);
        var draft = plan.Build(s);
        Assert.Equal(2, draft.Current.Clips.Count);
        Assert.Equal(640000, draft.Current.Duration);
        Assert.Equal(2, draft.Current.Dialogue.Cues.Count);
        Assert.Equal(3, plan.Build(s, [pause, rest]).Current.Dialogue.Cues.Count);
    }

    [Fact]
    public void InvalidOrStaleDraftLeavesSessionUntouched()
    {
        var s = Session(); var before = s.Current;
        var valid = EditProposal.Parse("""{"edits":[{"op":"remove","n":2}]}""", before);
        var draft = valid.Build(s);
        s.Split(175000);
        Assert.False(s.CommitDraft(before, draft));
        Assert.Throws<InvalidOperationException>(() => valid.Build(s));
        var state = s.Current;
        var all = EditProposal.Parse("""{"edits":[{"op":"cut","from":0,"to":10}]}""", state);
        Assert.Throws<InvalidOperationException>(() => all.Build(s));
        Assert.Same(state, s.Current);
    }
}

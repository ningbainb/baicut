namespace BaiCut.Core;

/// <summary>Audio and transcript measurements. These candidates may be reviewed individually or supplied as evidence to a model.</summary>
public static class ReviewEdits
{
    public static EditProposal Clean(EditSnapshot state, SpeechEvidence sound, PauseRules rules, bool repetition, bool fillers)
    {
        return new(state, "保留正常呼吸间隔和最后一遍完整表达。", Candidates(state.Dialogue.Cues, sound, rules, repetition, fillers));
    }
    public static IReadOnlyList<EditInstruction> Candidates(IReadOnlyList<CaptionCue> cues, SpeechEvidence sound, PauseRules rules, bool repetition = true, bool fillers = true)
    {
        var actions = sound.Silences(rules).Select(t => t.Start == 0 ? EditProposal.Cut(t, "片头准备", EvidenceKind.Intro) :
            t.End == sound.Duration ? EditProposal.Cut(t, "片尾空白", EvidenceKind.Outro) : EditProposal.Cut(t, "压缩停顿", EvidenceKind.Pause)).ToList();
        if (repetition) actions.AddRange(SpeechEvidence.Repetitions(cues).Select(t => EditProposal.Cut(t, "前一次重录", EvidenceKind.Retake)));
        if (fillers) actions.AddRange(SpeechEvidence.Fillers(cues).Select(t => EditProposal.Cut(t, "语气词", EvidenceKind.Filler)));
        return actions.OrderBy(t => t.Start).ToArray();
    }
}

namespace BaiCut.Core;

/// <summary>A revision belongs to a single editor and a single turn. Every write is
/// evaluated against a private timeline, including the time shifts caused by previous tools.</summary>
public sealed class AgentDraft
{
    private readonly List<string> _activity = [];
    private EditSession _work;
    public EditSnapshot Basis { get; }
    public EditSnapshot State => _work.Current;
    public int Selected => _work.Selected;
    public IReadOnlyList<string> Activity => _activity;
    private readonly string _turn = Guid.NewGuid().ToString("N");
    private int _revision;
    public string Revision => _turn + "-" + _revision;
    public bool Changed => _revision > 0;
    public AgentDraft(EditSession current)
    {
        Basis = current.Current;
        _work = current.Fork();
    }

    public void Check(string revision)
    {
        if (revision != Revision) throw new InvalidOperationException("当前时间线或剪点已变化。请先重新调用 timeline_get 并核对时间。");
    }

    private void Accept(EditSession next, IEnumerable<string> labels)
    {
        if (!_work.CommitDraft(State, next)) return;
        _revision++;
        _activity.AddRange(labels);
    }

    public void Apply(string revision, EditProposal proposal, Action<EditSession, EditInstruction>? render = null)
    {
        Check(revision);
        if (!ReferenceEquals(proposal.Basis, State)) throw new InvalidOperationException("请重新读取当前时间线。");
        var next = proposal.Build(_work, render: render);
        Accept(next, proposal.Changes.Select(c => c.Label));
    }

    public void Update(string revision, string label, Func<EditSession, bool> change)
    {
        Check(revision);
        var next = _work.Fork();
        if (!change(next)) throw new InvalidOperationException("无法应用操作。请查看当前的片段、范围和属性。");
        Accept(next, [label]);
    }

    public bool Commit(EditSession session) => Changed && session.CommitDraft(Basis, _work);
}

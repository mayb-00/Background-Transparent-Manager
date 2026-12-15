namespace BTM.Core;

// An acceptance run has no persistent 'on' state. Only the plan the reviewer saw
// can be applied, and the independent observation cannot prevent an undo attempt.
public sealed class TrialCycle(ISettings settings, IJournal journal)
{
    public static bool SamePlan(Plan approved, Plan current) =>
        approved.Installation == current.Installation && approved.Changes.SequenceEqual(current.Changes);

    public void Run(Plan approved, Func<Plan> prepare, Action verifyApplied, Action verifyOriginal)
    {
        if (!SamePlan(approved, prepare())) throw new InvalidOperationException("接管范围或指纹已变化，未开始试验。");
        verifyOriginal();
        var tx = new Transaction(settings, journal);
        tx.Apply(approved);
        try { verifyApplied(); }
        finally { tx.Restore(); }
        verifyOriginal();
    }
}

namespace BTM.Core;

// An acceptance run has no persistent 'on' state. Only the plan the reviewer saw
// can be applied, and the independent observation cannot prevent an undo attempt.
public sealed class TrialCycle(ISettings settings, IJournal journal)
{
    public static bool SamePlan(Plan approved, Plan current) =>
        approved.Installation == current.Installation && approved.Changes.SequenceEqual(current.Changes);

    public static bool Complete(Plan approved, Backup receipt, Phase expected) =>
        expected is Phase.Managed or Phase.Restored && receipt.Phase == expected && SamePlan(approved, receipt.Plan) &&
        receipt.Attempted == approved.Changes.Length && receipt.Released == (expected == Phase.Managed ? 0 :
            approved.Changes.Aggregate(0, (mask, item) => mask | (1 << (int)item.Slot)));

    // A pinned, fully released two-entry receipt can precede a new three-entry trial.
    // It never authorizes restoration or persistent management under the new plan.
    public static bool PriorTrial(Plan approved, Backup receipt, DateTimeOffset captured, string? pinned, string? actual) =>
        pinned is { Length: 64 } && pinned == actual && receipt.Started <= receipt.Updated && receipt.Updated < captured &&
        approved.Changes is [{ Slot: Slot.Login }, { Slot: Slot.Scheduled }, { Slot: Slot.Preload }] &&
        Complete(new Plan(approved.Installation, approved.Changes[1..]), receipt, Phase.Restored);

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

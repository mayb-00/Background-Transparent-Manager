namespace BTM.Core;

// Only reapply entries that match the entire original setting (including fingerprint).
// A third value or a partial journal blocks the whole repair. Never rewrite the backup.
public static class RestrictionReview
{
    public static Change[] Reverted(Plan plan, Backup receipt, Func<Slot, Setting> read)
    {
        if (!TrialCycle.Complete(plan, receipt, Phase.Managed)) throw new InvalidOperationException("管理记录不完整。");
        var reverted = new List<Change>();
        foreach (var change in plan.Changes)
        {
            var actual = read(change.Slot);
            if (actual == change.Before) reverted.Add(change);
            else if (actual != change.After) throw new InvalidOperationException("有外部修改，不能自动重建限制。");
        }
        return [.. reverted];
    }
}

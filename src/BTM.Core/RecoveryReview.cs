namespace BTM.Core;

public enum RecoveryState { ManagedValue, OriginalValue, Conflict, Unreadable, Released, NotAttempted }
public sealed record RecoveryItem(Slot Slot, RecoveryState State);

// Presentation only. The review receives a reader, never an ISettings writer or journal.
public static class RecoveryReview
{
    public static RecoveryItem[] Inspect(Plan approved, Backup saved, Func<Slot, Setting?> read)
    {
        var attempted = approved.Changes.Take(saved.Attempted).Aggregate(0, (mask, c) => mask | (1 << (int)c.Slot));
        if (!TrialCycle.SamePlan(approved, saved.Plan) || saved.Attempted < 0 || saved.Attempted > approved.Changes.Length ||
            (saved.Released & ~attempted) != 0 || saved.Phase is not (Phase.Managed or Phase.Applying or Phase.Restoring) ||
            (saved.Phase == Phase.Managed && !TrialCycle.Complete(approved, saved, Phase.Managed)) ||
            (saved.Phase == Phase.Applying && saved.Released != 0))
            throw new InvalidDataException("管理记录不适用于当前恢复范围。");
        return approved.Changes.Select((c, i) => new RecoveryItem(c.Slot, State(c, i))).ToArray();

        RecoveryState State(Change c, int i)
        {
            if (i >= saved.Attempted) return RecoveryState.NotAttempted;
            if ((saved.Released & (1 << (int)c.Slot)) != 0) return RecoveryState.Released;
            var current = read(c.Slot);
            if (current == null) return RecoveryState.Unreadable;
            if (current == c.After) return RecoveryState.ManagedValue;
            return current == c.Before ? RecoveryState.OriginalValue : RecoveryState.Conflict;
        }
    }
}

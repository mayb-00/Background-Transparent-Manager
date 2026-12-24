namespace BTM.Core;

// In-memory execution coordinator, not an authority. Only the owning adapter can validate a live
// handle, the session/transaction and the user's ticket. No rule or PID can dispatch an action here.
public enum ResidualStep { RequestClose, AdapterFallback }
public sealed record ResidualResult(int Requested, int Finished, int SelectedRemaining, int OthersRemaining)
{
    public bool Empty => SelectedRemaining == 0 && OthersRemaining == 0;
}

public sealed class ResidualBatch
{
    private readonly PreservedInstance[] selected, pinned;
    private readonly HashSet<PreservedInstance> remaining;
    private readonly bool cooperativeOnly;
    private int consumed;

    // All handles, including exclusions, must remain pinned by the adapter. Neither a matching
    // executable nor a parent relationship grants ownership. Unclaimed peers are protected.
    public static ResidualBatch ForPinnedCohort(long startedUtcTicks, PreservedInstance[] baseline,
        PreservedInstance[] scope, PreservedInstance[] owned, PreservedInstance[] approved)
    {
        if (startedUtcTicks <= 0 || baseline.Length > 32 || scope.Length is < 1 or > 32 ||
            owned.Length is < 1 or > 8 || approved.Length is < 1 or > 8) throw Changed();
        return new(startedUtcTicks, [.. baseline], [.. scope], [.. owned], [.. approved]);
    }

    private ResidualBatch(long start, PreservedInstance[] baseline, PreservedInstance[] scope,
        PreservedInstance[] owned, PreservedInstance[] approved)
    {
        static bool Valid(PreservedInstance[] items) => items.All(p => p is
            { CreatedUtcTicks: > 0, Instance: { Pid: > 0, Role: Role.Background } } &&
            !string.IsNullOrWhiteSpace(p.Instance.Path) && !string.IsNullOrWhiteSpace(p.Instance.File)) &&
            items.DistinctBy(p => p.Instance.Pid).Count() == items.Length;
        if (!Valid(baseline) || !Valid(scope) || !Valid(owned) || !Valid(approved) ||
            baseline.Any(p => p.CreatedUtcTicks >= start) ||
            scope.Any(p => p.CreatedUtcTicks == start || (p.CreatedUtcTicks < start
                ? !baseline.Contains(p) : PreservedStart.Excludes(baseline, p.Instance))) ||
            owned.Any(p => p.CreatedUtcTicks <= start || !scope.Contains(p)) ||
            approved.Any(p => !owned.Contains(p))) throw Changed();
        // All pre-start pins are required, even when already absent from the approval snapshot.
        // An absent pin that is still alive aborts at the very first refresh.
        pinned = [.. baseline, .. scope.Where(p => p.CreatedUtcTicks > start)];
        selected = owned.Where(approved.Contains).ToArray();
        remaining = [.. scope];
        cooperativeOnly = true;
    }

    public ResidualBatch(Instance[] pending, PreservedInstance[] excluded, PreservedInstance[] owned, Instance[] approved)
    {
        pinned = [.. owned];
        var prior = excluded.Where(x => pending.Contains(x.Instance)).ToArray();
        PreservedInstance[] scope = [.. pinned, .. prior];
        if (pending.Length is < 1 or > 8 || pending.Length != scope.Length ||
            pending.DistinctBy(x => x.Pid).Count() != pending.Length ||
            !PreservedStart.MatchesPreview(scope, scope) || scope.Any(x => !pending.Contains(x.Instance) || string.IsNullOrWhiteSpace(x.Instance.Path)) ||
            pinned.Any(x => PreservedStart.Excludes(excluded, x.Instance)) ||
            approved.Length == 0 || approved.Distinct().Count() != approved.Length)
            throw Changed();
        selected = pinned.Where(x => approved.Contains(x.Instance)).ToArray();
        if (selected.Length != approved.Length) throw Changed();
        remaining = [.. scope];
    }

    private static InvalidOperationException Changed() => new("本轮组件范围或实例已变化，停止处理。请重新核对。");

    // No automatic escalation. A separate fallback is only available to adapters which already have that authority.
    public async Task<ResidualResult> RunAsync(Func<PreservedInstance[]> refresh, Func<PreservedInstance, bool> exited,
        Func<PreservedInstance, bool> validate, Func<PreservedInstance, ResidualStep, Task<bool>> request,
        Func<Task> settle, CancellationToken token, bool allowAdapterFallback = false)
    {
        if (Interlocked.Exchange(ref consumed, 1) != 0 || (cooperativeOnly && allowAdapterFallback)) throw Changed();
        var requested = new HashSet<PreservedInstance>();
        void Check()
        {
            token.ThrowIfCancellationRequested();
            var current = refresh();
            if (current.Length > remaining.Count || current.Distinct().Count() != current.Length ||
                current.Any(x => !remaining.Contains(x))) throw Changed();
            remaining.IntersectWith(current);
            // A missing entry with a live pin is not an exit. A stale snapshot also cannot authorize a request.
            foreach (var p in pinned)
                if (remaining.Contains(p) == exited(p)) throw Changed();
            token.ThrowIfCancellationRequested();
        }
        foreach (var item in selected)
        {
            bool sent = false;
            foreach (var step in new[] { ResidualStep.RequestClose, ResidualStep.AdapterFallback })
            {
                if (step == ResidualStep.AdapterFallback && !allowAdapterFallback) break;
                Check();
                if (!remaining.Contains(item)) break;
                if (!validate(item)) throw Changed();
                // Ownership checks may block (e.g. signer or command-line verification). Recheck
                // the full scope again so a reopen during that work can still veto dispatch.
                Check();
                if (!remaining.Contains(item) || exited(item)) break;
                token.ThrowIfCancellationRequested();
                sent |= await request(item, step);
                token.ThrowIfCancellationRequested();
                if (exited(item)) break;
            }
            if (sent) requested.Add(item);
            if (exited(item)) remaining.Remove(item);
        }
        token.ThrowIfCancellationRequested();
        await settle();
        Check();
        int live = selected.Count(remaining.Contains);
        return new(requested.Count, requested.Count(x => !remaining.Contains(x)), live, remaining.Count - live);
    }
}

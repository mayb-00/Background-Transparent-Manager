using System.Diagnostics;

namespace BTM.App;

// Deadlines are monotonic. A timeout is never evidence of process exit or consent.
internal static class ExitTiming
{
    internal static readonly TimeSpan Protection = TimeSpan.FromSeconds(6);
    internal static readonly TimeSpan NormalClose = TimeSpan.FromSeconds(2);
    internal static readonly TimeSpan Settle = TimeSpan.FromSeconds(2);

    internal static async Task DelayUntil(Stopwatch clock, TimeSpan deadline, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        while (clock.Elapsed < deadline)
            await Task.Delay(Math.Max(1, (int)Math.Ceiling((deadline - clock.Elapsed).TotalMilliseconds)), token);
    }

    // Cancellation of this deadline only disarms the wait, never the caller's token.
    internal static async Task<bool> ObserveUntil(Func<CancellationToken, Task> observe, Stopwatch clock,
        TimeSpan deadline, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var remaining = deadline - clock.Elapsed;
        if (remaining <= TimeSpan.Zero) return false;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(remaining);
        try
        {
            await observe(timeout.Token);
            token.ThrowIfCancellationRequested();
            return true;
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !token.IsCancellationRequested)
        {
            // Timers can fire a fraction early. Don't shorten a minimum wait.
            await DelayUntil(clock, deadline, token);
            return false;
        }
    }

    // Only while an exit decision is outstanding. The UI has its own two-minute
    // expiry. Slow scans never overlap, and a completed answer adds no delay.
    internal static async Task<T> WatchPrompt<T>(Task<T> answer, Action recheck, Action dismiss)
    {
        for (int sample = 0; sample < 13 && !answer.IsCompleted; sample++)
        {
            var interval = TimeSpan.FromSeconds(sample switch { 0 => 2, 1 => 5, _ => 10 });
            try { return await answer.WaitAsync(interval); }
            catch (TimeoutException)
            {
                if (answer.IsCompleted) return await answer; // Includes a fault from the prompt itself.
            }
            try { recheck(); }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // The UI may already have submitted an answer. Drain it before
                // releasing pins and the launch slot; never use it after a veto.
                dismiss();
                await answer;
                throw;
            }
        }
        return await answer;
    }

    // Use part of the existing grace period for one extra veto-only scan. A late
    // consent goes straight to the existing pre-action checks at the deadline.
    internal static TimeSpan? Checkpoint(TimeSpan elapsed)
    {
        var remaining = Protection - elapsed;
        return remaining >= TimeSpan.FromSeconds(2) ? elapsed + remaining / 2 : null;
    }

    internal static async Task<bool> ObserveGrace(Func<CancellationToken, Task> observe, Stopwatch clock,
        Action recheck, CancellationToken token)
    {
        if (Checkpoint(clock.Elapsed) is { } at)
        {
            if (await ObserveUntil(observe, clock, at, token)) return true;
            token.ThrowIfCancellationRequested();
            if (clock.Elapsed < Protection) recheck();
        }
        return await ObserveUntil(observe, clock, Protection, token);
    }

    // Only overlap the quiet period when ALL pinned instances exited without action.
    internal static TimeSpan NaturalDeadline(TimeSpan lastObservedExit) =>
        lastObservedExit + Settle > Protection ? lastObservedExit + Settle : Protection;
}

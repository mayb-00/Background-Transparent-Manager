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

    // Only overlap the quiet period when ALL pinned instances exited without action.
    internal static TimeSpan NaturalDeadline(TimeSpan lastObservedExit) =>
        lastObservedExit + Settle > Protection ? lastObservedExit + Settle : Protection;
}

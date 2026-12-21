using System.Diagnostics;

namespace BTM.Core;

// Single-use barrier between the first live pair and exit processing. No prompt,
// consent, cleanup ticket or launch capability exists on the paused side.
public sealed class LockResume
{
    private enum Phase { Initial, Armed, Paused, Checking, Resumed, Closed }
    private readonly object sync = new();
    private readonly TaskCompletionSource paused = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<TimeSpan> unlocked = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Stopwatch elapsed = new();
    private Phase phase;
    private Task? exit;
    public bool StoppedOnLock { get; private set; }

    public bool TryPause()
    {
        lock (sync)
        {
            if (phase != Phase.Armed || exit!.IsCompleted) return false;
            phase = Phase.Paused;
            elapsed.Start();
            paused.SetResult();
            return true;
        }
    }

    public void Unlock()
    {
        lock (sync)
        {
            if (phase == Phase.Paused) unlocked.TrySetResult(elapsed.Elapsed);
        }
    }

    // Always wait for the original pair's first exit on success. A failed or
    // interrupted check must unwind the round, never return normally to BeginExit.
    public async Task<bool> WaitForExit(Task firstExit, Func<bool> verify, Action<string> trace,
        CancellationToken token, TimeSpan? timeout = null)
    {
        var limit = timeout ?? TimeSpan.FromSeconds(60);
        if (limit <= TimeSpan.Zero || limit > TimeSpan.FromSeconds(60)) throw new ArgumentOutOfRangeException(nameof(timeout));
        lock (sync)
        {
            if (phase != Phase.Initial) throw new InvalidOperationException();
            token.ThrowIfCancellationRequested();
            exit = firstExit;
            phase = Phase.Armed;
        }
        try
        {
            trace("lock-resume armed");
            await Task.WhenAny(firstExit, paused.Task).WaitAsync(token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            lock (sync)
            {
                if (phase == Phase.Armed)
                {
                    phase = Phase.Closed;
                    return false;
                }
            }
            trace("lock-resume paused");
            string failure = "interrupted";
            TimeSpan checkedAt = default;
            try
            {
                var remaining = limit - elapsed.Elapsed;
                if (remaining <= TimeSpan.Zero) throw new TimeoutException();
                await Task.WhenAny(firstExit, unlocked.Task).WaitAsync(remaining, token).ConfigureAwait(false);
                lock (sync) phase = Phase.Checking;
                token.ThrowIfCancellationRequested();
                if (firstExit.IsCompleted) failure = "pair-ended";
                else if (elapsed.Elapsed >= limit) failure = "timeout";
                else if (!verify()) failure = "mismatch";
                else lock (sync)
                {
                    token.ThrowIfCancellationRequested();
                    checkedAt = elapsed.Elapsed;
                    if (firstExit.IsCompleted) failure = "pair-ended";
                    else if (checkedAt >= limit) failure = "timeout";
                    else phase = Phase.Resumed;
                }
            }
            catch (TimeoutException) { failure = "timeout"; }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex) when (ex is not OutOfMemoryException) { failure = "unavailable"; }
            if (phase != Phase.Resumed)
            {
                StoppedOnLock = true;
                trace("lock-resume " + failure);
                throw new OperationCanceledException(token);
            }
            // Record only a successful transition. First unlock notification wins;
            // the second interval includes worker scheduling and all read-only checks.
            var wait = await unlocked.Task.ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            trace("lock-resume continued");
            trace(FormattableString.Invariant($"lock-timing waitMs={(long)wait.TotalMilliseconds} recheckMs={(long)(checkedAt - wait).TotalMilliseconds}"));
            await firstExit.WaitAsync(token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return true;
        }
        finally { lock (sync) phase = Phase.Closed; }
    }
}

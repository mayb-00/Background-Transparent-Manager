namespace BTM.Core;

// One-shot diagnostics only. The session token is already cancelled when Record runs.
// Neither an unlock nor a successful sample can reset it or return an admission decision.
public sealed class LockProbe(CancellationToken owner) : IDisposable
{
    private readonly TaskCompletionSource unlocked = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(owner);
    private int locked, sampled;

    public void Lock()
    {
        if (Interlocked.Exchange(ref locked, 1) != 0) { Interrupt(); return; }
        stop.CancelAfter(TimeSpan.FromSeconds(60));
    }

    public void Unlock()
    {
        if (Volatile.Read(ref locked) != 0 && !unlocked.TrySetResult()) Interrupt();
    }

    public void Interrupt() => stop.Cancel();

    public async Task Record(Task firstExit, Func<bool> matches, Action<string> trace)
    {
        if (Volatile.Read(ref locked) == 0 || Interlocked.Exchange(ref sampled, 1) != 0) return;
        string result;
        try
        {
            await Task.WhenAny(firstExit, unlocked.Task).WaitAsync(stop.Token).ConfigureAwait(false);
            stop.Token.ThrowIfCancellationRequested();
            if (firstExit.IsCompleted) result = "pair-ended";
            else
            {
                bool same = matches();
                result = firstExit.IsCompleted ? "pair-ended" : same ? "pair-present" : "mismatch";
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException) { result = "unavailable"; }
        trace("lock-probe " + (stop.IsCancellationRequested ? "interrupted" : result));
    }

    public void Dispose() => stop.Dispose();
}

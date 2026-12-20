using System.Runtime.Versioning;

namespace BTM.App;

internal enum LaunchAdmission { Acquired, Busy, ReopenRequested }

// Windows gives Local objects a Terminal Services session namespace. Callers add
// the verified user SID and stable installation key, not the executable path/alias.
[SupportedOSPlatform("windows")]
internal sealed class LaunchSlot : IDisposable
{
    [ThreadStatic] private static HashSet<string>? held;
    private readonly string name;
    private readonly Mutex owner, transition;
    private readonly EventWaitHandle pending, reopened;
    private bool owns;

    internal LaunchSlot(string scope)
    {
        name = @"Local\BTM.P2." + scope;
        owner = new(false, name + ".Owner");
        try
        {
            transition = new(false, name + ".Transition");
            try
            {
                pending = new(false, EventResetMode.ManualReset, name + ".Pending");
                try { reopened = new(false, EventResetMode.ManualReset, name + ".Reopened"); }
                catch { pending.Dispose(); throw; }
            }
            catch { transition.Dispose(); throw; }
        }
        catch { owner.Dispose(); throw; }
    }

    internal bool Reopened => reopened.WaitOne(0);

    // Acquire and Dispose on the same thread. Background workers only enter the short transition lock.
    internal LaunchAdmission Enter(bool requestReopen) => UnderTransition(() =>
    {
        held ??= new(StringComparer.Ordinal);
        if (!held.Contains(name) && Acquire(owner, 0))
        {
            owns = true;
            held.Add(name);
            pending.Reset();
            reopened.Reset();
            return LaunchAdmission.Acquired;
        }
        if (!requestReopen || !pending.WaitOne(0) || Reopened) return LaunchAdmission.Busy;
        reopened.Set();
        return LaunchAdmission.ReopenRequested;
    });

    internal void BeginExit() => UnderTransition(() =>
    {
        if (!owns) throw new InvalidOperationException("没有受管会话，无法开始退出处理。");
        pending.Set();
        return true;
    });

    // Serialize the last cancellation check and a single cleanup action with a
    // reopen request. Never wait for the target to exit while holding this lock.
    internal T Cleanup<T>(CancellationToken token, Func<T> action) => UnderTransition(() =>
    {
        if (!owns || !pending.WaitOne(0) || Reopened) throw new OperationCanceledException();
        token.ThrowIfCancellationRequested();
        return action();
    });

    private T UnderTransition<T>(Func<T> action)
    {
        if (!Acquire(transition, 3000)) throw new InvalidOperationException("受管会话正忙，请稍后重试。");
        try { return action(); }
        finally { transition.ReleaseMutex(); }
    }

    private static bool Acquire(Mutex mutex, int milliseconds)
    {
        try { return mutex.WaitOne(milliseconds); }
        catch (AbandonedMutexException) { return true; }
    }

    public void Dispose()
    {
        if (owns)
        {
            owner.ReleaseMutex();
            held!.Remove(name);
            owns = false;
        }
        reopened.Dispose();
        pending.Dispose();
        transition.Dispose();
        owner.Dispose();
    }
}

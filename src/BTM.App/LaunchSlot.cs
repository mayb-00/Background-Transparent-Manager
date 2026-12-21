using System.Runtime.Versioning;

namespace BTM.App;

internal enum SessionHint { None, Observing, Pending, Cleaning, Unknown }
internal enum LaunchAdmission { Acquired, Busy, ReopenRequested, Queued, CleanupIncomplete, Forwarded, Observing }

// Local objects are scoped to the Windows desktop session. The caller adds the
// user SID and stable installation key. No shared signal grants cleanup authority.
[SupportedOSPlatform("windows")]
internal sealed class LaunchSlot : IDisposable
{
    // Windows mutexes are recursive on one thread, including a nested UI loop.
    [ThreadStatic] private static HashSet<string>? held;
    private readonly string name, queueName;
    private readonly Mutex owner, transition, queue;
    private readonly EventWaitHandle pending, reopened, cleaning, verified, offer, forwarded, observing;
    private int round;
    private bool offered;
    private readonly List<WaitHandle> handles = [];
    private bool owns, waiting, requireVerified, exitStarted, confirmed;

    internal LaunchSlot(string scope)
    {
        name = @"Local\BTM.P2." + scope;
        queueName = name + ".Queue";
        try
        {
            owner = Track(new Mutex(false, name + ".Owner"));
            transition = Track(new Mutex(false, name + ".Transition"));
            queue = Track(new Mutex(false, queueName));
            pending = Signal("Pending");
            reopened = Signal("Reopened");
            cleaning = Signal("Cleaning");
            verified = Signal("Verified");
            offer = Signal("ContinueOffer");
            forwarded = Signal("ContinueRequest");
            observing = Signal("Observing");
        }
        catch { Dispose(); throw; }

        EventWaitHandle Signal(string suffix) => Track(new EventWaitHandle(false, EventResetMode.ManualReset, name + "." + suffix));
        T Track<T>(T handle) where T : WaitHandle { handles.Add(handle); return handle; }
    }

    // Read existing events without acquiring the launch or queue mutex and without
    // creating signals. This can never request reopening or authorize an action.
    internal static SessionHint Peek(string scope)
    {
        try
        {
            if (Set("Cleaning")) return SessionHint.Cleaning;
            if (Set("Pending")) return SessionHint.Pending;
            return Set("Observing") ? SessionHint.Observing : SessionHint.None;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return SessionHint.Unknown; }

        bool Set(string suffix)
        {
            if (!EventWaitHandle.TryOpenExisting(@"Local\BTM.P2." + scope + "." + suffix, out var signal)) return false;
            using (signal) return signal.WaitOne(0);
        }
    }

    internal bool Reopened => reopened.WaitOne(0);

    // Enter, retry and Dispose on the UI thread. One waiting launch reserves
    // the next admission; duplicates cannot overtake it as the owner exits.
    internal LaunchAdmission Enter(bool requestReopen, bool allowForward = false) => UnderTransition(() =>
    {
        held ??= new(StringComparer.Ordinal);
        if (owns || (waiting && requestReopen)) return LaunchAdmission.Busy;
        if (!waiting)
        {
            if (held.Contains(queueName) || !Acquire(queue, 0)) return LaunchAdmission.Busy;
            held.Add(queueName);
        }
        try
        {
            if (!held.Contains(name) && Acquire(owner, 0))
            {
                owns = true;
                held.Add(name);
                waiting = false;
                observing.Reset();
                if (requireVerified && !verified.WaitOne(0)) return LaunchAdmission.CleanupIncomplete;
                pending.Reset();
                reopened.Reset();
                cleaning.Reset();
                verified.Reset();
                offer.Reset();
                forwarded.Reset();
                return LaunchAdmission.Acquired;
            }
            if (!requestReopen || Reopened) return LaunchAdmission.Busy;
            if (cleaning.WaitOne(0))
            {
                waiting = requireVerified = true;
                return LaunchAdmission.Queued;
            }
            if (!pending.WaitOne(0)) return observing.WaitOne(0) ? LaunchAdmission.Observing : LaunchAdmission.Busy;
            reopened.Set();
            if (allowForward && offer.WaitOne(0))
            {
                forwarded.Set();
                return LaunchAdmission.Forwarded;
            }
            waiting = true;
            return LaunchAdmission.ReopenRequested;
        }
        finally { if (!waiting) ReleaseQueue(); }
    });

    // Presentation hint only. An observer and an ordinary lock conflict both
    // refuse the request; this event grants no launch or cleanup capability.
    internal void SetObserving(bool active)
    {
        if (!owns || (active && (exitStarted || confirmed)))
            throw new InvalidOperationException("当前会话无法标记为观察中。");
        if (active) observing.Set(); else observing.Reset();
    }

    internal int BeginExit() => UnderTransition(() =>
    {
        if (!owns || exitStarted) throw new InvalidOperationException("无法重复开始退出处理。");
        observing.Reset();
        exitStarted = true;
        pending.Set();
        return ++round;
    });

    // Offer only after pinning the complete eligible set. The sender can request
    // a fresh launch prompt, never a launch or cleanup without a user response.
    internal bool OfferContinuation(int ticket) => UnderTransition(() =>
    {
        if (!owns || ticket != round || !exitStarted || confirmed || Reopened || !pending.WaitOne(0)) return false;
        offered = true;
        return offer.Set();
    });

    internal bool FinishPrompt(int ticket, CancellationToken token) => UnderTransition(() =>
    {
        if (!owns || ticket != round || !exitStarted || confirmed || !pending.WaitOne(0)) return false;
        pending.Reset();
        offer.Reset();
        bool resume = offered && Reopened && forwarded.WaitOne(0) && !token.IsCancellationRequested;
        offered = false;
        if (!resume) return false;
        forwarded.Reset();
        reopened.Reset();
        exitStarted = false;
        return true;
    });

    // Serialize the user's affirmative response with competing launch requests.
    // If a reopen won the race, even a late Yes cannot revive the old consent.
    internal bool ConfirmExit(CancellationToken token, int ticket = 1) => UnderTransition(() =>
    {
        if (!owns || ticket != round || !exitStarted || confirmed || Reopened || !pending.WaitOne(0) || token.IsCancellationRequested) return false;
        pending.Reset();
        offer.Reset();
        offered = false;
        cleaning.Set();
        confirmed = true;
        return true;
    });

    internal T Cleanup<T>(CancellationToken token, Func<T> action) => UnderTransition(() =>
    {
        if (!owns || !confirmed || Reopened) throw new OperationCanceledException();
        token.ThrowIfCancellationRequested();
        return action();
    });

    // Signal only after final inventory reports zero remaining components.
    // A crash, cancellation or conflict never implies success to the queued UI.
    internal void CompleteCleanup(CancellationToken token) => Cleanup(token, () =>
    {
        confirmed = false;
        return verified.Set();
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

    private void ReleaseQueue()
    {
        queue.ReleaseMutex();
        held!.Remove(queueName);
        waiting = false;
    }

    public void Dispose()
    {
        if (waiting) ReleaseQueue();
        if (owns)
        {
            observing.Reset();
            owner.ReleaseMutex();
            held!.Remove(name);
            owns = false;
        }
        foreach (var handle in handles) handle.Dispose();
    }
}

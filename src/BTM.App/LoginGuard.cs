using BTM.Core;

namespace BTM.App;

// A foreground, user-requested maintenance window, independent of session cleanup.
// No scheduled task, persistent option, elevated process or blanket repair permission.
internal sealed class LoginGuard : IDisposable
{
    private readonly SessionBoundary boundary;
    private readonly HostScope host;
    private readonly DateTimeOffset transaction;
    private readonly GuardWindow window;
    private readonly LabProfile profile;
    private readonly CancellationTokenSource life = new();
    private bool pending;
    internal LoginGuard(LabProfile profile)
    {
        this.profile = profile;
        ManagedSession.RequireDesktop(profile);
        if (profile.Host == null) throw new InvalidOperationException();
        host = new(profile);
        transaction = new MachineJournal().Load()?.Started ?? throw new InvalidDataException();
        using var slot = Acquire();
        if (host.Reverted(transaction).Length != 0) throw new InvalidOperationException("请先处理当前冲突，再开启限时维护。");
        window = new(transaction);
        boundary = new(life.Token);
    }
    private LaunchSlot Acquire()
    {
        var slot = new LaunchSlot(profile.LaunchScope);
        try
        {
            if (slot.Enter(false) != LaunchAdmission.Acquired) throw new InvalidOperationException("正在使用应用，请先等待本次会话结束。");
            return slot;
        }
        catch { slot.Dispose(); throw; }
    }
    internal bool Cancelled => boundary.Token.IsCancellationRequested;
    internal void Cancel() => life.Cancel();
    internal bool Tick(StudyPoint point)
    {
        void Validate()
        {
            boundary.Token.ThrowIfCancellationRequested();
            if (!window.InTime || !point.Complete || point.Enabled == null || point.Version != profile.Version ||
                new MachineJournal().Load() is not { Phase: Phase.Managed } b || b.Started != transaction)
                throw new InvalidOperationException("限时维护条件已变化，已停止。");
        }
        Validate();
        if (!pending && point.Enabled == 0) return false;
        if (point.Processes.Length > 0) throw new InvalidOperationException("检测到回写时应用仍在运行，已停止限时维护。");
        using var slot = Acquire();
        var exact = host.Reverted(transaction);
        if (exact.Length != 1) throw new InvalidOperationException("入口变化，未自动处理。");
        pending = true;
        if (!window.Check(transaction, exact)) return false;
        Validate();
        host.Reapply(transaction, exact, Validate);
        return true;
    }
    public void Dispose() { life.Cancel(); boundary.Dispose(); life.Dispose(); }
}

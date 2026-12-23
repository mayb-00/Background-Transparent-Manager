namespace BTM.Core;

// Byte counts stay in memory. Only direction of change is reported.
public readonly record struct IoTotals(ulong Read, ulong Written);
public enum Presence { Unknown, Visible, Hidden, TrayRole, Background, NotSeen, StableBackground, StableEmpty }
public enum Turn { None, MainLost, MainReturned, MainReplaced, WindowHidden, WindowReturned, ComponentReturned }
public enum CounterTrend { Unknown, NoIncrease, Increase, Repeated }
public enum WorkQuestion { Verify, CheckReturn, KeepAvailable, CheckActivity, Wait, NoRegisteredProcess }
public sealed record WorkSnapshot(Presence Presence, Turn Transition, CounterTrend Cpu, CounterTrend Reads, CounterTrend Writes,
    WorkQuestion Question);

// A cue to ask about work, never a prediction of user consent or a task classifier.
public sealed class WorkReview
{
    private StudyPoint? previous;
    private bool seenMain, seenAny;
    private readonly ObservationRun run = new();
    private static readonly WorkSnapshot Unknown = new(Presence.Unknown, Turn.None, CounterTrend.Unknown,
        CounterTrend.Unknown, CounterTrend.Unknown, WorkQuestion.Verify);
    public int Frames { get; private set; }
    public WorkSnapshot Current { get; private set; } = Unknown;
    public void Break()
    {
        previous = null;
        Frames = 0;
        seenMain = seenAny = false;
        run.Interrupt();
        Current = Unknown;
    }
    public void Add(StudyPoint point)
    {
        var old = previous;
        run.Add(point);
        var items = point.Processes;
        if (run.Phase == RunPhase.Interrupted || items.Any(p => p.Id <= 0 || p.Created <= 0 || p.Created > point.At.UtcTicks ||
            !Enum.IsDefined(p.Role) || p.CpuTicks < 0) || items.DistinctBy(p => p.Id).Count() != items.Length)
        { Break(); return; }
        var prior = old?.Processes.ToDictionary(p => (p.Id, p.Created)) ?? [];
        bool same = old != null && items.Length != 0 && prior.Count == items.Length;
        bool overlap = false, cpu = false, reads = false, writes = false, measured = true;
        foreach (var p in items)
        {
            if (!prior.TryGetValue((p.Id, p.Created), out var q)) { same = false; continue; }
            if (p.Role != q.Role || p.Label != q.Label || p.CpuTicks < q.CpuTicks) { Break(); return; }
            overlap |= p.Role == Role.Main;
            cpu |= p.CpuTicks > q.CpuTicks;
            if (p.Io is not { } now || q.Io is not { } before) { measured = false; continue; }
            if (now.Read < before.Read || now.Written < before.Written) { Break(); return; }
            reads |= now.Read > before.Read;
            writes |= now.Written > before.Written;
        }
        var state = point.State switch
        {
            RuntimeState.Visible => Presence.Visible,
            RuntimeState.MainHidden => Presence.Hidden,
            RuntimeState.Tray => Presence.TrayRole,
            RuntimeState.Background => run.Phase == RunPhase.BackgroundOnly ? Presence.StableBackground : Presence.Background,
            _ => run.Finished ? Presence.StableEmpty : Presence.NotSeen
        };
        bool main = state is Presence.Visible or Presence.Hidden;
        bool wasMain = old?.State is RuntimeState.Visible or RuntimeState.MainHidden;
        var turn = main && wasMain && !overlap ? Turn.MainReplaced :
            main && !wasMain && seenMain ? Turn.MainReturned :
            !main && wasMain ? Turn.MainLost :
            overlap && old?.State == RuntimeState.Visible && state == Presence.Hidden ? Turn.WindowHidden :
            overlap && old?.State == RuntimeState.MainHidden && state == Presence.Visible ? Turn.WindowReturned :
            !main && seenAny && old?.State == RuntimeState.Absent && items.Length > 0 ? Turn.ComponentReturned : Turn.None;
        CounterTrend Change(bool increased, CounterTrend last) => !same ? CounterTrend.Unknown : !increased ? CounterTrend.NoIncrease :
            last is CounterTrend.Increase or CounterTrend.Repeated ? CounterTrend.Repeated : CounterTrend.Increase;
        var c = Change(cpu, Current.Cpu);
        var r = measured ? Change(reads, Current.Reads) : CounterTrend.Unknown;
        var w = measured ? Change(writes, Current.Writes) : CounterTrend.Unknown;
        var question = turn is Turn.MainReturned or Turn.MainReplaced or Turn.ComponentReturned ? WorkQuestion.CheckReturn :
            state == Presence.StableEmpty ? WorkQuestion.NoRegisteredProcess :
            state is Presence.Visible or Presence.Hidden or Presence.TrayRole ? WorkQuestion.KeepAvailable :
            state == Presence.NotSeen ? WorkQuestion.Wait :
            same && (cpu || measured && (reads || writes)) ? WorkQuestion.CheckActivity :
            !same || !measured ? WorkQuestion.Verify : WorkQuestion.Wait;
        Current = new(state, turn, c, r, w, question);
        Frames++;
        previous = point;
        seenAny |= items.Length > 0;
        seenMain |= main;
    }
}

namespace BTM.Core;

public enum RunPhase { Waiting, InUse, InTray, Settling, BackgroundOnly, Empty, Interrupted }
public enum StartClue { Unknown, AlreadyPresent, ShellParent, ManagerParent, Appeared, Replacement, Reopened }

// For finite read-only sessions. An observed transition is never a reason to close a process.
public sealed class ObservationRun
{
    private StudyPoint? previous, candidate;
    private bool sawMain;
    public RunPhase Phase { get; private set; } = RunPhase.Waiting;
    public StartClue Clue { get; private set; }
    public int Cycles { get; private set; }
    public bool StartedWithBackground { get; private set; }
    public TimeSpan? ArrivalDelay { get; private set; }
    public bool Finished => Phase == RunPhase.Empty;
    private static bool Main(StudyPoint item) => item.State is RuntimeState.MainHidden or RuntimeState.Visible;
    private static bool Same(ObservedProcess a, ObservedProcess b) => a.Id == b.Id && a.Created == b.Created && a.Role == b.Role;
    public void Interrupt()
    {
        previous = candidate = null;
        sawMain = StartedWithBackground = false;
        ArrivalDelay = null;
        Clue = StartClue.Unknown;
        Phase = RunPhase.Interrupted;
    }
    public void Add(StudyPoint point)
    {
        if (!point.Complete || string.IsNullOrWhiteSpace(point.Version) || point.Version == "未知" ||
            previous != null && (point.At <= previous.At || point.At - previous.At > TimeSpan.FromSeconds(20) || previous.Version != point.Version))
        {
            Interrupt();
            return;
        }
        var before = previous;
        previous = point;
        if (Main(point))
        {
            var mains = point.Processes.Where(p => p.Role == Role.Main).ToArray();
            if (before == null || !Main(before) || !mains.Any(p => before.Processes.Any(old => Same(old, p))))
            {
                bool replaced = before != null && Main(before);
                bool reopening = sawMain || Finished;
                Cycles++;
                StartedWithBackground = before?.Processes.Any(p => p.Role == Role.Background) == true;
                ArrivalDelay = before?.State == RuntimeState.Absent ? point.At - before.At : null;
                Clue = before == null ? StartClue.AlreadyPresent : replaced ? StartClue.Replacement : reopening ? StartClue.Reopened :
                    before.State != RuntimeState.Absent ? StartClue.Appeared :
                    mains.All(m => m.Source == ParentHint.Manager) ? StartClue.ManagerParent :
                    mains.All(m => m.Source == ParentHint.Shell) ? StartClue.ShellParent : StartClue.Appeared;
            }
            candidate = null; sawMain = true; Phase = RunPhase.InUse;
            return;
        }
        if (point.State == RuntimeState.Tray)
        {
            candidate = null; Phase = RunPhase.InTray; return;
        }
        if (!sawMain)
        {
            if (point.State != RuntimeState.Absent || !Finished) Phase = RunPhase.Waiting;
            return;
        }
        if (candidate == null || candidate.State != point.State || candidate.Processes.Length != point.Processes.Length ||
            !candidate.Processes.All(a => point.Processes.Any(b => Same(a, b))))
        {
            candidate = point;
            Phase = RunPhase.Settling;
            return;
        }
        if (point.At - candidate.At < TimeSpan.FromSeconds(5)) return;
        Phase = point.State == RuntimeState.Absent ? RunPhase.Empty : RunPhase.BackgroundOnly;
        if (Finished) { sawMain = false; candidate = null; }
    }
}

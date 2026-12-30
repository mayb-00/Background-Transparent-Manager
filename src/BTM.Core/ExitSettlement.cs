namespace BTM.Core;

// Review only. The trusted host retains the original handles and supplies their exit observations.
public sealed class ExitSettlement
{
    private enum Phase { Ready, Pending, Spent }
    private readonly Lock gate = new();
    private readonly ExitChoice enabled;
    private readonly DeskPin[] reviewed;
    private readonly long startedMs;
    private long lastMs;
    private int index;
    private Phase phase;

    public bool ActionAuthorized => false;

    public ExitSettlement(ExitChoice enabled, DeskPin[] reviewed, long startedMs)
        : this(null, enabled, reviewed, startedMs) { }

    public ExitSettlement(ExitChoice enabled, DeskPin[] reviewed, long startedMs, ExitGroup group)
        : this(group ?? throw new InvalidDataException(), enabled, reviewed, startedMs) { }

    private ExitSettlement(ExitGroup? group, ExitChoice enabled, DeskPin[] reviewed, long startedMs)
    {
        if (enabled is not { Mode: ExitMode.Enabled } || startedMs < 0 || reviewed is not { Length: <= 2 })
            throw new InvalidDataException();

        this.enabled = enabled;
        this.startedMs = lastMs = startedMs;
        this.reviewed = [.. reviewed];
        foreach (var pin in this.reviewed)
            if (pin is not { Id: > 0, Created: > 0, Parent: > 0, Window: >= 0 } || pin.Id == pin.Parent ||
                string.IsNullOrWhiteSpace(pin.File) || (pin.Window == 0) != (pin.WindowThread == 0))
                throw new InvalidDataException();
        if (group != null && !group.MatchesDeparture(this.reviewed))
            throw new InvalidDataException();
        if (this.reviewed is [var a, var b] && ((group == null && a.Parent != b.Parent) || a.Id == b.Id ||
            string.Equals(a.File, b.File, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException();
    }

    public DeskPin? Next(ExitChoice current, DeskPin[] observed, long nowMs)
    {
        lock (gate)
        {
            if (phase != Phase.Ready || !enabled.Continues(current) || nowMs < lastMs || nowMs - startedMs >= 15000 ||
                observed == null || observed.Length != reviewed.Length - index ||
                !reviewed.Skip(index).ToHashSet().SetEquals(observed))
                throw Reject();

            lastMs = nowMs;
            if (index == reviewed.Length)
            {
                phase = Phase.Spent;
                return null;
            }
            phase = Phase.Pending;
            return reviewed[index];
        }
    }

    public void Confirm(DeskPin held, bool exited)
    {
        lock (gate)
        {
            if (phase != Phase.Pending || !exited || held != reviewed[index]) throw Reject();
            index++;
            phase = Phase.Ready;
        }
    }

    private InvalidDataException Reject()
    {
        phase = Phase.Spent;
        return new InvalidDataException();
    }
}

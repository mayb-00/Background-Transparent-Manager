namespace BTM.Core;

// Single observer, one review. Returned pins describe observations, not authority to act.
public sealed class ExitGroup
{
    private readonly DeskPin[] children;
    private bool spent;
    private DeskPin[]? departure;
    public DeskPin Main { get; }

    // No assertion about launch time. Both observations must contain a live visible primary
    // and any cleanup candidates must still be newer, direct children of that primary.
    public static ExitGroup Attach(DeskPin[] first, DeskPin[] second, string entry, string tray, string guard, string widget) =>
        new(first, second, entry, tray, guard, widget, 0);

    public static ExitGroup AttachWidget(DeskPin[] first, DeskPin[] second, string entry, string tray, string guard, string widget) =>
        new(first, second, entry, tray, guard, widget, 0, allowTrayWidget: true);

    public ExitGroup(DeskPin[] baseline, DeskPin[] first, DeskPin[] second, string entry, string tray,
        string guard, string widget, long boundaryUtcTicks)
        : this(first, second, entry, tray, guard, widget, boundaryUtcTicks)
    {
        if (baseline is not { Length: 0 }) throw new InvalidDataException();
    }

    private ExitGroup(DeskPin[] first, DeskPin[] second, string entry, string tray,
        string guard, string widget, long boundaryUtcTicks, bool allowTrayWidget = false)
    {
        string[] images = [entry, tray, guard, widget];
        if (boundaryUtcTicks < 0 || images.Any(string.IsNullOrWhiteSpace) ||
            images.Distinct(StringComparer.OrdinalIgnoreCase).Count() != images.Length ||
            first is not { Length: >= 2 and <= 60 } || !SameGroup(first, second) ||
            first.Any(p => p.Id <= 0 || p.Created <= boundaryUtcTicks || !images.Contains(p.File) ||
                p.Window < 0 || (p.Window == 0) != (p.WindowThread == 0) ||
                p.Window != 0 && p.File != entry && p.File != widget))
            throw new InvalidDataException();

        var visible = first.Where(p => p.File == entry && p.Window != 0).ToArray();
        if (visible.Length != 1) throw new InvalidDataException();
        Main = visible[0];
        children = first.Where(p => p.File == guard || p.File == widget).ToArray();
        if (children.DistinctBy(p => p.File).Count() != children.Length ||
            children.Any(p => p.Created <= Main.Created || p.Window == Main.Window || p.WindowThread == Main.WindowThread))
            throw new InvalidDataException();

        foreach (var child in children)
        {
            if (child.Parent == Main.Id) continue;
            if (!allowTrayWidget || child.File != widget ||
                first.Where(p => p.File == tray).ToArray() is not [var bridge] || bridge.Parent != Main.Id ||
                child.Parent != bridge.Id || bridge.Created <= Main.Created || child.Created <= bridge.Created)
                throw new InvalidDataException();
        }
    }

    private static bool SameGroup(DeskPin[] first, DeskPin[] second) =>
        second != null && second.Length == first.Length && first.All(p => p != null) &&
        first.DistinctBy(p => p.Id).Count() == first.Length && first.ToHashSet().SetEquals(second);

    public DeskPin[] Review(DeskPin postedMain, int heldExitCode, long elapsedMs, DeskPin[] firstRemaining,
        DeskPin[] secondRemaining, long stableMs, bool revoked)
    {
        if (revoked || postedMain != Main)
        {
            spent = true;
            throw new InvalidDataException();
        }
        return ObserveDeparture(heldExitCode, elapsedMs, firstRemaining, secondRemaining, stableMs);
    }

    // Passive observation: no claim that a close message was sent or the user chose exit.
    public DeskPin[] ObserveDeparture(int heldExitCode, long elapsedMs, DeskPin[] firstRemaining,
        DeskPin[] secondRemaining, long stableMs)
    {
        if (spent) throw new InvalidDataException();
        spent = true;
        if (heldExitCode != 0 || elapsedMs is < 0 or >= 30000 ||
            stableMs < 5000 || stableMs > elapsedMs || firstRemaining == null || firstRemaining.Length > children.Length)
            throw new InvalidDataException();
        DeskPin[] snapshot = [.. firstRemaining];
        if (!SameGroup(snapshot, secondRemaining) || snapshot.Any(p => !children.Contains(p)))
            throw new InvalidDataException();
        departure = snapshot;
        return [.. snapshot];
    }

    internal bool TakeDeparture(DeskPin[] reviewed)
    {
        var snapshot = Interlocked.Exchange(ref departure, null);
        return snapshot != null && SameGroup(snapshot, reviewed);
    }
}

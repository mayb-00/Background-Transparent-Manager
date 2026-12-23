namespace BTM.Core;

// A sampled absence of main and tray is not proof of user intent or an instruction to stop a process.
public enum AfterUsePhase { NoBaseline, InUse, TrayPresent, Recheck, Clear, Background }
public sealed record AfterUseReport(AfterUsePhase Phase, int Samples, int Original, int Later,
    int WindowHints, int NewWindowHints, int Reappearances,
    [property: System.Text.Json.Serialization.JsonIgnore] long? PrivateMiB);

internal sealed class AfterUse
{
    private readonly record struct Key(int Id, long Created);
    private HashSet<Key> original = [];
    private HashSet<Key> visible = [];
    private bool sawMain, absent, hadBackground;
    private int samples, windowStarts, returns;
    private long start;
    internal AfterUseReport Current { get; private set; } = Empty(AfterUsePhase.NoBaseline);
    private static AfterUseReport Empty(AfterUsePhase phase) => new(phase, 0, 0, 0, 0, 0, 0, null);

    // Called only after the containing timeline has validated continuity and instance mapping.
    internal void Add(StudyPoint point)
    {
        bool main = point.Processes.Any(p => p.Role == Role.Main);
        bool tray = point.Processes.Any(p => p.Role == Role.Tray);
        if (main || tray)
        {
            // A tray returning on its own ends this interval but cannot establish a new main baseline.
            sawMain = main || sawMain && !absent;
            absent = false;
            samples = windowStarts = returns = 0;
            original = point.Processes.Where(p => p.Role == Role.Background).Select(Id).ToHashSet();
            visible = point.Processes.Where(p => p.Role == Role.Background && p.Visible).Select(Id).ToHashSet();
            Current = Empty(main ? AfterUsePhase.InUse : AfterUsePhase.TrayPresent);
            return;
        }
        if (!sawMain) { Current = Empty(AfterUsePhase.NoBaseline); return; }
        var items = point.Processes;
        if (!absent || hadBackground != (items.Length != 0)) start = point.At.UtcTicks;
        if (absent && !hadBackground && items.Length != 0) returns++;
        absent = true;
        hadBackground = items.Length != 0;
        original.IntersectWith(items.Select(Id));
        var windows = items.Where(p => p.Visible).Select(Id).ToHashSet();
        windowStarts += windows.Count(k => !visible.Contains(k));
        visible = windows;
        var phase = point.At.UtcTicks - start < TimeSpan.TicksPerSecond * 5 ? AfterUsePhase.Recheck :
            hadBackground ? AfterUsePhase.Background : AfterUsePhase.Clear;
        long? memory = items.Any(p => p.PrivateBytes < 0) ? null :
            (long)(items.Sum(p => (decimal)p.PrivateBytes) / 1048576m);
        Current = new(phase, ++samples, original.Count, items.Length - original.Count, windows.Count,
            windowStarts, returns, memory);
    }
    private static Key Id(ObservedProcess process) => new(process.Id, process.Created);
}

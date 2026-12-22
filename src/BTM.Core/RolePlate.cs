namespace BTM.Core;

// Presentation only. Multiple cards may describe the same process. A conflicting
// role invalidates the split, not the deduplicated process count. Never merge PIDs alone.
public sealed record RolePlate(int Registered, int Missing, int Active, int BackgroundOnly,
    int Processes, long PrivateBytes, int? Main, int? Tray, int? Background)
{
    public bool HasSample => Registered > Missing;
    public static RolePlate From(IEnumerable<StudyPoint?> points)
    {
        int registered = 0, missing = 0, active = 0, background = 0;
        var unique = new Dictionary<(int, long), ObservedProcess>();
        bool ambiguous = false;
        foreach (var point in points)
        {
            registered++;
            if (point is not { Complete: true }) { missing++; continue; }
            if (point.Processes.Length > 0) active++;
            if (point.State == RuntimeState.Background) background++;
            foreach (var process in point.Processes)
            {
                var key = (process.Id, process.Created);
                if (!unique.TryAdd(key, process) && unique[key].Role != process.Role) ambiguous = true;
                if (!Enum.IsDefined(process.Role)) ambiguous = true;
            }
        }
        int? Count(Role role) => registered == missing || ambiguous ? null : unique.Values.Count(p => p.Role == role);
        return new(registered, missing, active, background, unique.Count, unique.Values.Sum(p => p.PrivateBytes),
            Count(Role.Main), Count(Role.Tray), Count(Role.Background));
    }
}

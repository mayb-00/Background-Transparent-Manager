namespace BTM.Core;

public enum DepartureStage { Visible, Hidden, Closing, Verifying, Candidate, Empty, Retain, Expired }

// Single observer. Only describes the sampled lineage; never proof of intent or a dispatch ticket.
public sealed class DepartureWitness
{
    private readonly DeskPin main, guard;
    private Dictionary<int, DeskPin> prior;
    private long last, stableSince = -1;
    public DepartureStage Stage { get; private set; }
    public bool ActionAuthorized => false;
    public bool Finished => Stage is DepartureStage.Candidate or DepartureStage.Empty or DepartureStage.Retain or DepartureStage.Expired;

    public DepartureWitness(OfflineProfile profile, DeskPin[] initial, int observedParent)
    {
        if (!profile.Current || profile.Tree != null || profile.Pair != null || profile.Service != null ||
            profile.ManualClose || profile.TrackLauncher || profile.Residual.Length == 0 || initial.Length is < 2 or > 60 ||
            initial.Any(p => p.Id <= 0 || p.Created <= 0 || (p.Window == 0) != (p.WindowThread == 0) ||
                !profile.Images.Any(i => i.File == p.File))) throw new InvalidDataException();
        prior = initial.ToDictionary(p => p.Id);
        main = initial.Single(p => p.Window != 0);
        guard = initial.Single(p => p.File == profile.Residual);
        if (main.File != profile.Images[0].File || guard.Id == main.Id || observedParent != main.Id ||
            guard.Created < main.Created || guard.Parent != 0 && guard.Parent != main.Id || !DeskApproval.CanFinish(profile, [guard]))
            throw new InvalidDataException();
    }

    // null exitCode means the held main process is still running. Missing samples fail closed.
    public DepartureStage Observe(long ms, DeskPin[]? pins, int? exitCode)
    {
        if (Finished || ms < last || pins == null || pins.Length > prior.Count || exitCode is not (null or 0))
            return Stage = DepartureStage.Retain;
        if (ms >= 90000) return Stage = DepartureStage.Expired;
        last = ms;
        var current = new Dictionary<int, DeskPin>();
        foreach (var p in pins)
        {
            if (!current.TryAdd(p.Id, p) || !prior.TryGetValue(p.Id, out var prev) ||
                p != prev && !(prev == main && p == main with { Window = 0, WindowThread = 0 }))
                return Stage = DepartureStage.Retain;
        }
        prior = current;
        if (current.ContainsKey(main.Id) != (exitCode == null)) return Stage = DepartureStage.Retain;
        if (exitCode == null) return Stage = current[main.Id].Window == 0 ? DepartureStage.Hidden : DepartureStage.Visible;
        if (pins.Length > 0 && !(pins.Length == 1 && pins[0] == guard)) return Stage = DepartureStage.Closing;
        // If the guard exits naturally during the grace interval, start the empty interval anew.
        var end = pins.Length == 0 ? DepartureStage.Empty : DepartureStage.Candidate;
        if (stableSince < 0 || pending != end) { stableSince = ms; pending = end; }
        return Stage = ms - stableSince >= 5000 ? end : DepartureStage.Verifying;
    }
    private DepartureStage pending;
}

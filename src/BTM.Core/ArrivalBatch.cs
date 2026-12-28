namespace BTM.Core;

// Single-use hints only. No process discovery details leave the observer.
public sealed class ArrivalBatch
{
    private readonly Dictionary<string, HashSet<string>> targets = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> remaining = new(StringComparer.Ordinal);
    private readonly HashSet<string> claimed = [];
    private readonly Dictionary<string, long> retry = [];
    public int Remaining => remaining.Count;
    public bool ActionAuthorized => false;

    public ArrivalBatch((string Id, string Name)[] profiles)
    {
        if (profiles.Length is < 1 or > 13) throw new InvalidDataException();
        foreach (var (id, name) in profiles)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(name) || !remaining.Add(id))
                throw new InvalidDataException();
            if (!targets.TryGetValue(name, out var group)) targets[name] = group = [];
            group.Add(id);
        }
    }

    public void Match(string imageName, HashSet<string> hits)
    {
        if (targets.TryGetValue(imageName, out var ids))
            foreach (var id in ids) if (remaining.Contains(id)) hits.Add(id);
    }

    public string[] Claim(HashSet<string> hits)
    {
        var ids = hits.Where(remaining.Remove).Order(StringComparer.Ordinal).ToArray();
        claimed.UnionWith(ids);
        return ids;
    }

    public bool RetryEmptyHint(string id, long now)
    {
        if (now < 0 || now > long.MaxValue - 10000 || !claimed.Contains(id)) return false;
        return retry.TryAdd(id, now + 10000);
    }

    public void ReopenDue(long now)
    {
        foreach (var (id, due) in retry)
            if (due >= 0 && now >= due)
            {
                remaining.Add(id);
                retry[id] = -1;
            }
    }

    public sealed class Late
    {
        private readonly DeskPin[] baseline;
        private readonly string main;
        private long last;
        private int seen;
        private bool stopped;

        public Late(DeskPin[] pins, string mainFile, long ms)
        {
            if (ms < 0 || !pins.Any(p => p.File == mainFile) || QuietReview.Compare(pins, pins) != "same-sample") throw new InvalidDataException();
            baseline = [.. pins];
            main = mainFile;
            last = ms;
        }

        public string Observe(DeskPin[]? current, long ms)
        {
            if (stopped) throw new InvalidOperationException();
            var state = ms < last ? "incomplete" : Decide(baseline, current, main, ms - last);
            last = ms;
            if (state == "stable-arrival" && ++seen < 2) return "late-check";
            stopped = true;
            return state == "stable-arrival" ? "late-stable" : "late-retained";
        }
    }

    public static string Decide(DeskPin[]? first, DeskPin[]? second, string mainFile, long gapMs)
    {
        if (first == null || second == null || gapMs is < 2000 or > 15000) return "incomplete";
        if (!first.Any(pin => pin.File == mainFile))
            return second.Any(pin => pin.File == mainFile) ? "retain-changed" : "unconfirmed-hint";
        return QuietReview.Compare(first, second) switch
        {
            "same-sample" => "stable-arrival",
            "incomplete" => "incomplete",
            _ => "retain-changed"
        };
    }
}

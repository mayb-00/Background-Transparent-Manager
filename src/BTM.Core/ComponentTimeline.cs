namespace BTM.Core;

// Output contains component ordinals only. No filenames, process IDs, time stamps or executable instructions.
public enum ComponentBehavior { NotSeen, Main, Tray, BeforeMain, Alongside, Delayed, Outlasted, Returned, Replaced, SameImageChildren }
public enum ComponentReview { CheckSharing, VerifyPurpose, CheckLogin, CheckRestart, PreserveWork, RepeatObservation, CheckTask }
public sealed record ComponentSignal(int Index, int? EnabledLogin, PurposeHint[] Metadata);
public sealed record ComponentSummary(int Index, int Samples, int Arrivals, int WithMain, int AfterMain,
    int? EnabledLogin, bool LoginChanged, PurposeHint[] Hints, ComponentBehavior[] Behavior, ComponentReview[] Review);
public sealed record Relationship(int Parent, int Child, int Frames, int DistinctStarts);
public sealed record ComponentReport(int Frames, ComponentSummary[] Nodes, Relationship[] Edges)
{
    public AfterUseReport? AfterUse { get; init; }
}

// State bounded by the card and the last complete snapshot. Only consecutive evidence counts.
internal sealed class ComponentTimeline(StudyRule card)
{
    private sealed class Node
    {
        internal int Samples, Arrivals, WithMain, AfterMain;
        internal int? Login;
        internal bool LoginChanged;
        internal readonly HashSet<PurposeHint> Hints = [];
        internal readonly HashSet<ComponentBehavior> Behavior = [];
    }
    private readonly record struct Instance(int Id, long Created);
    private readonly record struct Seen(int Index, int Parent, long? After);
    private readonly Dictionary<(int, int), Relationship> edges = [];
    private readonly Dictionary<int, Node> nodes = [];
    private Dictionary<Instance, Seen> last = [];
    private AfterUse afterUse = new();
    private bool sawMain, hadMain;
    private int frames;
    internal bool LoginChanged => nodes.Values.Any(n => n.LoginChanged);
    internal bool TaskClue => nodes.Values.Any(n => n.Hints.Count > 0 && n.Samples > 0);
    internal void Clear()
    {
        afterUse = new();
        edges.Clear(); nodes.Clear(); last.Clear(); sawMain = hadMain = false; frames = 0;
    }
    // Caller already checks unique PID, time, version and role/label mapping.
    internal bool Add(StudyPoint point)
    {
        if (frames == 0)
            for (int i = 1; i <= card.Components.Length; i++) nodes[i] = new();
        var signals = point.ComponentSignals;
        if (signals.Any(x => !nodes.ContainsKey(x.Index) || x.EnabledLogin < 0) || signals.DistinctBy(x => x.Index).Count() != signals.Length)
            return false;
        var byId = point.Processes.ToDictionary(p => p.Id);
        var next = new Dictionary<Instance, Seen>();
        bool main = point.Processes.Any(p => p.Role == Role.Main);
        var present = new HashSet<int>();
        var frameEdges = new HashSet<(int, int)>();
        foreach (var p in point.Processes)
        {
            int index = Index(p);
            var id = new Instance(p.Id, p.Created);
            bool same = last.TryGetValue(id, out var old);
            if (same && (old.Index != index || old.Parent != p.Parent)) return false;
            var node = nodes[index];
            present.Add(index);
            if (p.Role == Role.Main) node.Behavior.Add(ComponentBehavior.Main);
            else
            {
                if (p.Role == Role.Tray) node.Behavior.Add(ComponentBehavior.Tray);
                if (!main && !sawMain) node.Behavior.Add(ComponentBehavior.BeforeMain);
                if (main) node.Behavior.Add(ComponentBehavior.Alongside);
            }
            long? since = null;
            if (!main && same)
            {
                since = hadMain ? point.At.UtcTicks : old.After;
                if (since != null && point.At.UtcTicks - since.Value >= TimeSpan.TicksPerSecond * 5)
                    node.Behavior.Add(ComponentBehavior.Outlasted);
            }
            next.Add(id, new(index, p.Parent, since));
            if (p.Parent <= 0 || !byId.TryGetValue(p.Parent, out var parent) || parent.Created >= p.Created) continue;
            int source = Index(parent);
            if (source == index) node.Behavior.Add(ComponentBehavior.SameImageChildren);
            var key = (source, index);
            var edge = edges.GetValueOrDefault(key) ?? new Relationship(source, index, 0, 0);
            edges[key] = edge with { Frames = edge.Frames + (frameEdges.Add(key) ? 1 : 0),
                DistinctStarts = edge.DistinctStarts + (!same && frames > 0 ? 1 : 0) };
        }
        foreach (var (index, node) in nodes)
        {
            var signal = signals.FirstOrDefault(s => s.Index == index);
            if (signal != null) node.Hints.UnionWith(signal.Metadata);
            if (node.Login.HasValue && signal?.EnabledLogin is int login && login != node.Login) node.LoginChanged = true;
            node.Login = signal?.EnabledLogin;
            if (!present.Contains(index)) continue;
            bool wasPresent = last.Values.Any(x => x.Index == index);
            if (frames > 0 && !wasPresent)
            {
                node.Arrivals++;
                if (main && hadMain) node.Behavior.Add(ComponentBehavior.Delayed);
                if (node.Samples > 0) node.Behavior.Add(ComponentBehavior.Returned);
            }
            if (wasPresent && !next.Any(x => x.Value.Index == index && last.ContainsKey(x.Key)))
                node.Behavior.Add(ComponentBehavior.Replaced);
            node.Samples++;
            if (main) node.WithMain++;
            else if (sawMain) node.AfterMain++;
        }
        afterUse.Add(point);
        last = next; hadMain = main; sawMain |= main; frames++;
        return true;
    }
    private int Index(ObservedProcess p) => Array.FindIndex(card.Components, c => c.Role == p.Role && c.Label == p.Label) + 1;
    internal ComponentReport Report(ComponentEvidence[] evidence)
    {
        var items = new List<ComponentSummary>();
        foreach (var item in evidence)
        {
            var n = nodes[item.Index];
            var review = new List<ComponentReview>();
            if (item.Shared) review.Add(ComponentReview.CheckSharing);
            if (n.LoginChanged || n.Login > 0) review.Add(ComponentReview.CheckLogin);
            if (n.Behavior.Overlaps([ComponentBehavior.Returned, ComponentBehavior.Replaced])) review.Add(ComponentReview.CheckRestart);
            if (n.Hints.Overlaps([PurposeHint.Transfer, PurposeHint.Media, PurposeHint.Update, PurposeHint.Diagnostics])) review.Add(ComponentReview.CheckTask);
            if (n.AfterMain > 0 || n.Behavior.Contains(ComponentBehavior.BeforeMain)) review.Add(ComponentReview.PreserveWork);
            if (n.Samples == 0 || n.Hints.Count != 1) review.Add(ComponentReview.VerifyPurpose);
            if (review.Count == 0) review.Add(ComponentReview.RepeatObservation);
            items.Add(new(item.Index, n.Samples, n.Arrivals, n.WithMain, n.AfterMain, n.Login, n.LoginChanged,
                [.. n.Hints.Order()], n.Samples == 0 ? [ComponentBehavior.NotSeen] : [.. n.Behavior.Order()], [.. review]));
        }
        return new(frames, [.. items], [.. edges.Values.OrderBy(x => x.Parent).ThenBy(x => x.Child)]) { AfterUse = afterUse.Current };
    }
}

namespace BTM.Core;

// This rates evidence for the current card, not a product or its management permissions.
public enum Coverage { L0, L1, L2, L3, L4, L5, L6, L7 }
public enum Pattern { MultipleMain, Hidden, Tray, Persistent, Cleared, Returned, LoginChanged, Shared, Replacement, Preexisting }
public enum ReviewStep { CheckIdentity, CheckRoles, ReviewSharing, CheckActivation, PreserveTasks, CaptureUse, RepeatCycle, ObserveOnly, CheckPurpose }
public sealed record ComponentEvidence(int Index, int? Instances, bool Shared, bool Ambiguous);
public sealed record Adaptation(Coverage Level, Pattern[] Patterns, ReviewStep[] Steps, ComponentEvidence[] Components)
{
    public static Adaptation Assess(StudyRule card, IEnumerable<StudyRule> library, StudyPoint? point,
        LifecycleTrace? trace = null, BehaviorFacts? saved = null)
    {
        card.Validate();
        var others = library.Where(c => c.Key != card.Key).ToArray();
        var files = others.SelectMany(c => c.Components.Select(p => c.Folder + "\\" + p.File)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var counts = card.Components.ToLookup(c => (c.Role, c.Label));
        bool valid = point is { Complete: true } && card.Version != "未知" && point.Version == card.Version;
        bool mapped = valid && point!.Processes.All(p => counts[(p.Role, p.Label)].Count() == 1) &&
            point.Processes.All(p => p.Id > 0 && p.Created > 0) && point.Processes.DistinctBy(p => p.Id).Count() == point.Processes.Length;
        var nodes = card.Components.Select((c, i) => new ComponentEvidence(i + 1,
            mapped ? point!.Processes.Count(p => p.Role == c.Role && p.Label == c.Label) : null,
            files.Contains(card.Folder + "\\" + c.File), counts[(c.Role, c.Label)].Count() != 1)).ToArray();
        bool ambiguous = nodes.Any(n => n.Ambiguous) || valid && !mapped;
        bool shared = nodes.Any(n => n.Shared) || others.Any(c => card.Services.Intersect(c.Services, StringComparer.OrdinalIgnoreCase).Any());
        var patterns = new HashSet<Pattern>();
        var steps = new List<ReviewStep>();
        var level = valid ? Coverage.L1 : Coverage.L0;
        if (!valid) steps.Add(ReviewStep.CheckIdentity);
        if (ambiguous) steps.Add(ReviewStep.CheckRoles);
        if (shared) { patterns.Add(Pattern.Shared); steps.Add(ReviewStep.ReviewSharing); }
        if (mapped && !ambiguous && point != null)
        {
            if (point.Processes.Any(p => p.Role == Role.Main)) level = Coverage.L2;
            if (point.Processes.Count(p => p.Role == Role.Main) > 1) patterns.Add(Pattern.MultipleMain);
            if (point.State == RuntimeState.MainHidden) patterns.Add(Pattern.Hidden);
            if (point.Processes.Any(p => p.Role == Role.Tray)) patterns.Add(Pattern.Tray);
            if (trace != null && trace.Matches(card, point))
            {
                patterns.UnionWith(trace.Patterns);
                if (trace.SawMain) level = Coverage.L2;
                if (trace.CompletedCycle) level = Coverage.L3;
                if (trace.HasTaskClue) steps.Add(ReviewStep.CheckPurpose);
            }
            // Saved counts can add cautions but cannot establish a current observation level.
            if (saved is { Valid: true })
            {
                if (saved.Returns > 0) patterns.Add(Pattern.Returned);
                if (saved.Background > 0) patterns.Add(Pattern.Persistent);
                if (saved.LoginChanges > 0) patterns.Add(Pattern.LoginChanged);
            }
            if (point.Enabled != 0 || patterns.Overlaps([Pattern.LoginChanged, Pattern.Returned, Pattern.Replacement]))
                steps.Add(ReviewStep.CheckActivation);
            if (point.State is RuntimeState.Background or RuntimeState.Tray or RuntimeState.MainHidden ||
                patterns.Overlaps([Pattern.Preexisting, Pattern.Persistent, Pattern.Tray, Pattern.Hidden])) steps.Add(ReviewStep.PreserveTasks);
            if (level < Coverage.L3) steps.Add(ReviewStep.CaptureUse);
            else if (steps.Count == 0 && saved is { Valid: true, Empty: > 0, Gaps: 0 }) steps.Add(ReviewStep.ObserveOnly);
            else steps.Add(ReviewStep.RepeatCycle);
        }
        return new(level, [.. patterns.Order()], [.. steps], nodes);
    }
}

// One in-memory observation segment. A registered app with no processes is not a completed cycle.
public sealed class LifecycleTrace(StudyRule card)
{
    private readonly byte[] identity = card.Encode();
    private readonly ComponentTimeline timeline = new(card);
    public ComponentReport? Inspect(StudyRule candidate, IEnumerable<StudyRule> library, StudyPoint? point)
    {
        if (point == null || !Matches(candidate, point)) return null;
        return timeline.Report(Adaptation.Assess(candidate, library, point, this).Components);
    }
    private readonly HashSet<Pattern> patterns = [];
    private readonly ObservationRun run = new();
    private StudyPoint? previous;
    private bool fromIdle;
    internal bool HasTaskClue => timeline.TaskClue;
    public bool SawMain { get; private set; }
    public int CompletedCycles { get; private set; }
    public bool CompletedCycle => CompletedCycles != 0;
    internal IEnumerable<Pattern> Patterns => patterns;
    internal bool Matches(StudyRule candidate, StudyPoint point) => ReferenceEquals(previous, point) && identity.SequenceEqual(candidate.Encode());
    public void Break()
    {
        timeline.Clear(); run.Interrupt(); patterns.Clear(); previous = null;
        fromIdle = SawMain = false;
        CompletedCycles = 0;
    }
    public void Add(StudyPoint p)
    {
        if (!p.Complete || p.Version != card.Version || p.Version == "未知" ||
            p.Processes.Any(x => x.Id <= 0 || x.Created <= 0 || card.Components.Count(c => c.Label == x.Label && c.Role == x.Role) != 1) ||
            p.Processes.DistinctBy(x => x.Id).Count() != p.Processes.Length ||
            previous != null && (p.At <= previous.At || (p.At - previous.At).TotalSeconds > 20))
        { Break(); return; }
        if (!timeline.Add(p)) { Break(); return; }
        if (timeline.LoginChanged || previous?.Enabled is int prior && p.Enabled is int n && n != prior) patterns.Add(Pattern.LoginChanged);
        if (CompletedCycle && previous?.State == RuntimeState.Absent && p.State == RuntimeState.Background) patterns.Add(Pattern.Returned);
        var before = run.Phase;
        run.Add(p);
        if (p.State == RuntimeState.MainHidden) patterns.Add(Pattern.Hidden);
        if (p.Processes.Any(x => x.Role == Role.Tray)) patterns.Add(Pattern.Tray);
        if (p.Processes.Count(x => x.Role == Role.Main) > 1) patterns.Add(Pattern.MultipleMain);
        if (run.Phase == RunPhase.InUse)
        {
            if (before != RunPhase.InUse)
                fromIdle = previous?.State == RuntimeState.Absent && before is RunPhase.Empty or RunPhase.Waiting;
            SawMain = true;
            if (run.StartedWithBackground) patterns.Add(Pattern.Preexisting);
            if (run.Clue is StartClue.Replacement or StartClue.Reopened) patterns.Add(Pattern.Replacement);
            if (run.Clue == StartClue.Replacement) fromIdle = false;
        }
        if (run.Phase == RunPhase.BackgroundOnly) patterns.Add(Pattern.Persistent);
        if (run.Finished)
        {
            patterns.Add(Pattern.Cleared);
            if (fromIdle && before != RunPhase.Empty) CompletedCycles++;
            fromIdle = false;
        }
        previous = p;
    }
}

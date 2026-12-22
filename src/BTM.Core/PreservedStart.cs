namespace BTM.Core;

// This is an exclusion list, never a grant to close anything. Not persisted across launches.
public sealed record PreservedInstance(Instance Instance, long CreatedUtcTicks);

public static class PreservedStart
{
    // An entry gate, not a substitute for per-instance verification.
    public static bool CanInspect(SessionRule rules, Instance[] current, bool queued) =>
        rules.AllowPreservedStart && !queued && current.Length > 0 && current.Length <= rules.Residuals.Length &&
        current.All(p => p.Role == Role.Background);

    // Only a registered background role with the ordinary session arguments can
    // be left in place. Do not accept a task launch or an alternate prior source.
    public static bool MayKeep(Instance instance, Residual rule, string expectedPath, string command,
        bool sameUser, int session, int desktop, long created, long managedSince, long observedAt) =>
        instance is { Role: Role.Background, Pid: > 0 } && sameUser && desktop > 0 && session == desktop &&
        managedSince > 0 && created > managedSince && created <= observedAt &&
        !string.IsNullOrWhiteSpace(rule.Argument) && rule.Argument != rule.PriorWindowArgument &&
        string.Equals(instance.Path, expectedPath, StringComparison.OrdinalIgnoreCase) &&
        Attribution.RunCommand(command, expectedPath, rule.Argument);

    // The UI may have been open for minutes. A disappearing instance is fine,
    // but a new PID, a reused PID or a different role must invalidate the preview.
    public static bool MatchesPreview(PreservedInstance[] preview, PreservedInstance[] current) =>
        preview.Length > 0 && UniqueBackground(preview) && UniqueBackground(current) && current.All(preview.Contains);

    // During startup only additions are allowed. A previously seen instance
    // disappearing or changing invalidates the whole attempt, even on PID reuse.
    public static bool ExtendsBaseline(PreservedInstance[] previous, PreservedInstance[] current, int expected) =>
        expected > 0 && current.Length <= expected && UniqueBackground(previous) && UniqueBackground(current) &&
        previous.All(current.Contains);

    private static bool UniqueBackground(PreservedInstance[] items) =>
        items.All(x => x.CreatedUtcTicks > 0 && x.Instance is { Role: Role.Background, Pid: > 0 }) &&
        items.DistinctBy(x => x.Instance.Pid).Count() == items.Length &&
        items.DistinctBy(x => x.Instance.Path, StringComparer.OrdinalIgnoreCase).Count() == items.Length;

    // Never select a preserved PID as a new cleanup target, even on PID reuse.
    public static bool Excludes(PreservedInstance[] kept, Instance target) =>
        kept.Any(x => x.Instance.Pid == target.Pid);
}

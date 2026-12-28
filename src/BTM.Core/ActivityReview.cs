namespace BTM.Core;

public enum TaskDomain { Audio, Playback, Download, Upload, Sync, Meeting, Edit, Export, Transfer }
public enum TaskSignal { Unknown, Active, Paused, Finishing, Clear }
public enum SignalSource { AudioSession, DownloadApi, Application, MediaClock }
public enum ActivityState { Unknown, Active, IdleConfirmed, BackgroundRequired, Settling, Conflict }

// The caller owns identity checks. A new session means a new cohort, even for a reused PID.
public sealed record TaskFact(Guid Session, TaskDomain Domain, TaskSignal Signal, SignalSource Source, long Ms);
public sealed record ActivityReview(ActivityState State, string Reason)
{
    public bool ActionAuthorized => false;
    public const int MaxAgeMs = 3000;

    public static ActivityReview Assess(Guid session, long now, TaskDomain[] scope, TaskFact[] facts, bool keep = false)
    {
        if (session == Guid.Empty || now < 0 || scope is null || facts is null || scope.Length == 0 || scope.Any(x => !Enum.IsDefined(x)) ||
            scope.Distinct().Count() != scope.Length || facts.Length > 32) return new(ActivityState.Unknown, "scope");
        var known = new Dictionary<TaskDomain, TaskSignal>();
        bool incomplete = false;
        foreach (var f in facts)
        {
            if (f is null || f.Session != session || !scope.Contains(f.Domain) || !Enum.IsDefined(f.Signal) ||
                f.Ms < 0 || f.Ms > now || !ValidSource(f)) return new(ActivityState.Conflict, "binding");
            if (now - f.Ms >= MaxAgeMs || f.Signal == TaskSignal.Unknown) { incomplete = true; continue; }
            if (!known.TryAdd(f.Domain, f.Signal) && known[f.Domain] != f.Signal)
                return new(ActivityState.Conflict, "disagreement");
        }
        if (keep) return new(ActivityState.BackgroundRequired, "user");
        if (known.ContainsValue(TaskSignal.Active)) return new(ActivityState.Active, "active");
        if (known.ContainsValue(TaskSignal.Paused)) return new(ActivityState.BackgroundRequired, "paused");
        if (known.ContainsValue(TaskSignal.Finishing)) return new(ActivityState.Settling, "finishing");
        if (incomplete || known.Count != scope.Length) return new(ActivityState.Unknown, "coverage");
        return new(ActivityState.IdleConfirmed, "scoped-only");
    }

    // A snapshot may describe the monitored transfers but cannot certify a whole browser.
    public static TaskFact Transfers(Guid sampledSession, DownloadFrame frame)
    {
        var slots = frame.Slots;
        var signal = !frame.ScopeComplete || frame.At < TimeSpan.Zero || frame.Windows < 0 ||
            slots is not { Length: > 0 and <= 128 } || slots.Any(x => !Enum.IsDefined(x)) ? TaskSignal.Unknown :
            slots.Contains(TransferState.Active) ? TaskSignal.Active :
            slots.Any(x => x is TransferState.Paused or TransferState.Resumable) ? TaskSignal.Paused :
            slots.All(x => x == TransferState.Complete) ? TaskSignal.Finishing : TaskSignal.Unknown;
        return new(sampledSession, TaskDomain.Download, signal, SignalSource.DownloadApi, frame.At.Ticks / TimeSpan.TicksPerMillisecond);
    }

    private static bool ValidSource(TaskFact f) => f.Source switch
    {
        SignalSource.AudioSession => f.Domain == TaskDomain.Audio && f.Signal is TaskSignal.Active or TaskSignal.Unknown,
        SignalSource.DownloadApi => f.Domain == TaskDomain.Download && f.Signal != TaskSignal.Clear,
        SignalSource.MediaClock => f.Domain == TaskDomain.Playback && f.Signal != TaskSignal.Clear,
        SignalSource.Application => true,
        _ => false
    };

    public static ActivityReview FromAudio(Guid session, long now, Guid sampledSession, long sampledAt, TaskEvidence evidence, bool keep = false)
    {
        var signal = evidence.Audio is AudioFact.Render or AudioFact.Capture or AudioFact.Both
            ? TaskSignal.Active : TaskSignal.Unknown;
        return Assess(session, now, Enum.GetValues<TaskDomain>(),
            [new(sampledSession, TaskDomain.Audio, signal, SignalSource.AudioSession, sampledAt)], keep);
    }
}

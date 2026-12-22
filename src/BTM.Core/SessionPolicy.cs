using System.Text.Json;

namespace BTM.Core;

public sealed record Residual(string File, string Argument, string? PriorWindowArgument = null)
{
    public bool Matches(string command, string path) => Attribution.RunCommand(command, path, Argument) ||
        (PriorWindowArgument != null && Attribution.RunCommand(command, path, PriorWindowArgument));
}
public sealed record SessionRule(string Config, string Staged, string[] Updaters, Residual[] Residuals,
    int? ConfirmAfterTrayCode = null, bool AllowPreservedStart = false, bool AllowContinuousReopen = false,
    bool ObserveLockPair = false, bool AllowLockResume = false, bool ExtendedLockWait = false, bool AllowShortSuspend = false)
{
    public void Validate(Rule app)
    {
        static bool Leaf(string s) => !string.IsNullOrWhiteSpace(s) && s == Path.GetFileName(s) && s.IndexOfAny(['/', '\\', ':']) < 0;
        if (AllowShortSuspend && (!AllowLockResume || ExtendedLockWait))
            throw new InvalidDataException("短暂挂起接续仅支持标准的一分钟接续策略。");
        if (ExtendedLockWait && !AllowLockResume)
            throw new InvalidDataException("延长锁屏等待需要先启用解锁接续。");
        if (AllowLockResume && (!AllowPreservedStart || ObserveLockPair))
            throw new InvalidDataException("解锁接续需要支持保留启动，且不能同时启用只读抽样。");
        if (AllowContinuousReopen && !AllowPreservedStart)
            throw new InvalidDataException("连续重开需要支持保留启动。");
        if (ConfirmAfterTrayCode is <= 0 or > 255 || !Leaf(Config) || !Config.EndsWith(".json") || !Leaf(Staged) || !Staged.EndsWith(".exe") ||
            Updaters.Any(f => !Leaf(f) || !f.EndsWith(".exe")) || Residuals.Length is 0 or > 8 ||
            Residuals.Any(r => !app.Programs.Any(p => p.File == r.File && p.Role == Role.Background) ||
                string.IsNullOrWhiteSpace(r.Argument) || r.Argument.Any(char.IsControl) ||
                (r.PriorWindowArgument is string alt && (r.File == app.Task.Target || string.IsNullOrWhiteSpace(alt) ||
                    alt.Any(char.IsControl) || alt != alt.Trim()))) ||
            Residuals.Count(r => r.PriorWindowArgument != null) > 1 ||
            Residuals.DistinctBy(r => r.File, StringComparer.OrdinalIgnoreCase).Count() != Residuals.Length)
            throw new InvalidDataException("无效的会话规则");
    }
}

// These observations can only narrow the next step; none grants cleanup consent.
public enum ExitReview { NoResiduals, PreservedOnly, IncompleteSignal, UnexpectedRole, CheckOwnership }

// Explicitly retaining the components is not the same as denying an intentional exit.
// Confirmed still requires the live owner's ticket and all per-instance checks.
public enum ExitResponse { Unconfirmed, Keep, Confirmed, KeepByPreference, Quiet }

public static class SessionPolicy
{
    public const string Unknown = "无法确认更新状态，已暂停修改和清理。";
    public static string? UpdateReason(string json, string app, string version, bool staged, bool updater)
    {
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowDuplicateProperties = false });
            var data = doc.RootElement;
            if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("app_name", out var name) || name.GetString() != app ||
                !data.TryGetProperty("cur_path", out var current) || current.GetString() != version) return Unknown;
            var hasFlag = data.TryGetProperty("need_update", out var flag);
            if (hasFlag && flag.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return Unknown;
            var target = data.TryGetProperty("new_path", out var next) ? next.GetString() : null;
            if (staged || updater || (hasFlag && flag.GetBoolean()) || !string.IsNullOrEmpty(target))
                return (Version.TryParse(target, out _) ? $"检测到待更新版本 {target}" : "检测到更新活动") + "，已暂停修改和清理。";
            return null;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { return Unknown; }
    }

    public static string? Block(AppSnapshot scan, bool managed)
    {
        if (!managed) return "当前没有有效的管理记录。";
        if (Policy.Block(scan) is string blocked) return blocked;
        if (scan.Enabled > 0 || scan.ServicesRunning > 0) return "启动配置已变化或仍有服务在运行，请重新核对。";
        return null;
    }

    // Presentation only, after rejection. A main role alone might be preheating;
    // never hide a partial, conflicting, or uncertain snapshot as a routine duplicate.
    // Tested is catalogue coverage, not the version pinned by the authorized host.
    public static bool DuplicateCandidate(AppSnapshot scan, string hostVersion) =>
        !scan.Example && scan.Install is { State: Installation.Verified, Root: not null } &&
        !string.IsNullOrWhiteSpace(hostVersion) && scan.Install.Version == hostVersion &&
        scan.Warnings.Length == 0 && scan.Uncertain == 0 && scan.Enabled == 0 && scan.ServicesRunning == 0 &&
        scan.Processes.Any(p => p.Role == Role.Main) && scan.Processes.Count(p => p.Role == Role.Tray) == 1 &&
        scan.Processes.All(p => p.Pid > 0) && scan.Processes.DistinctBy(p => p.Pid).Count() == scan.Processes.Length;

    public static bool PriorSet(Instance[] current, Instance[] approved, string taskPath, string? windowPath) =>
        approved.Length is 1 or 2 && current.Length == approved.Length && approved.All(current.Contains) &&
        approved.DistinctBy(p => p.Pid).Count() == approved.Length &&
        approved.DistinctBy(p => p.Path, StringComparer.OrdinalIgnoreCase).Count() == approved.Length &&
        approved.All(p => p.Role == Role.Background &&
            (string.Equals(p.Path, taskPath, StringComparison.OrdinalIgnoreCase) ||
             (windowPath != null && string.Equals(p.Path, windowPath, StringComparison.OrdinalIgnoreCase))));

    // A task-launched helper from before management is not a residual of the new
    // session. The caller must explicitly consent to this exact observed instance.
    public static bool ExistingHelper(Instance[] current, Instance? approved, string target,
        string argument, string command, bool sameUser, int session, int desktop, long created, long managedSince) =>
        approved is { Role: Role.Background } && current.Length == 1 && current[0] == approved &&
        string.Equals(approved.Path, target, StringComparison.OrdinalIgnoreCase) &&
        PriorIdentity(argument, target, command, sameUser, session, desktop, created, managedSince);

    public static bool PriorIdentity(string argument, string target, string command, bool sameUser,
        int session, int desktop, long created, long managedSince) =>
        !string.IsNullOrWhiteSpace(argument) && created > 0 && created < managedSince && sameUser && session == desktop && desktop > 0 &&
        Attribution.RunCommand(command, target, argument);

    // Even two successful exits can be an application restart, not user intent.
    public static bool MayAsk(int? configured, int? main, int? tray, TimeSpan mainAfterTray) =>
        tray == 0 && (main == 0
            ? mainAfterTray >= TimeSpan.FromSeconds(-15) && mainAfterTray <= TimeSpan.FromSeconds(15)
            : configured is > 0 and <= 255 && main == configured &&
              mainAfterTray > TimeSpan.Zero && mainAfterTray <= TimeSpan.FromSeconds(5));

    public static ExitReview ReviewExit(Instance[] pending, PreservedInstance[] kept,
        int? configured, int? main, int? tray, TimeSpan mainAfterTray)
    {
        if (pending.Length == 0) return ExitReview.NoResiduals;
        if (pending.Any(p => p.Role != Role.Background)) return ExitReview.UnexpectedRole;
        if (pending.All(p => PreservedStart.Excludes(kept, p))) return ExitReview.PreservedOnly;
        return MayAsk(configured, main, tray, mainAfterTray) ? ExitReview.CheckOwnership : ExitReview.IncompleteSignal;
    }

    public static bool StillPending(Instance[] pending, Instance[] current) =>
        pending.Length > 0 && pending.All(p => p.Role == Role.Background) && current.All(pending.Contains);

    public static bool Owned(string path, Residual rule, string command, bool sameUser, int session, int ownSession,
        long created, long started, long exited) => sameUser && session > 0 && session == ownSession &&
        created >= started && created <= exited && rule.Matches(command, path);
}

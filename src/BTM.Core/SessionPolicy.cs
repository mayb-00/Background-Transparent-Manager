using System.Text.Json;

namespace BTM.Core;

public sealed record Residual(string File, string Argument);
public sealed record SessionRule(string Config, string Staged, string[] Updaters, Residual[] Residuals,
    int? ConfirmAfterTrayCode = null)
{
    public void Validate(Rule app)
    {
        static bool Leaf(string s) => !string.IsNullOrWhiteSpace(s) && s == Path.GetFileName(s) && s.IndexOfAny(['/', '\\', ':']) < 0;
        if (ConfirmAfterTrayCode is <= 0 or > 255 || !Leaf(Config) || !Config.EndsWith(".json") || !Leaf(Staged) || !Staged.EndsWith(".exe") ||
            Updaters.Any(f => !Leaf(f) || !f.EndsWith(".exe")) || Residuals.Length is 0 or > 8 ||
            Residuals.Any(r => !app.Programs.Any(p => p.File == r.File && p.Role == Role.Background) ||
                string.IsNullOrWhiteSpace(r.Argument) || r.Argument.Any(char.IsControl)) ||
            Residuals.DistinctBy(r => r.File, StringComparer.OrdinalIgnoreCase).Count() != Residuals.Length)
            throw new InvalidDataException("无效的会话规则");
    }
}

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

    // A task-launched helper from before management is not a residual of the new
    // session. The caller must explicitly consent to this exact observed instance.
    public static bool ExistingHelper(Instance[] current, Instance? approved, string target,
        string argument, string command, bool sameUser, int session, int desktop, long created, long managedSince) =>
        approved is { Role: Role.Background } && current.Length == 1 && current[0] == approved &&
        !string.IsNullOrWhiteSpace(argument) && string.Equals(approved.Path, target, StringComparison.OrdinalIgnoreCase) &&
        created > 0 && created < managedSince && sameUser && session == desktop && desktop > 0 &&
        Attribution.RunCommand(command, target, argument);

    public static bool CleanExit(int? mainCode, int? trayCode, TimeSpan apart) =>
        mainCode == 0 && trayCode == 0 && apart.Duration() <= TimeSpan.FromSeconds(15);

    // This is only permission to ask, not evidence of intentional exit.
    public static bool MayAsk(int? configured, int main, int tray, TimeSpan mainAfterTray) =>
        configured is > 0 and <= 255 && main == configured && tray == 0 &&
        mainAfterTray > TimeSpan.Zero && mainAfterTray <= TimeSpan.FromSeconds(5);

    public static bool Owned(string path, string args, string command, bool sameUser, int session, int ownSession,
        long created, long started, long exited) => sameUser && session > 0 && session == ownSession &&
        created >= started && created <= exited && Attribution.RunCommand(command, path, args);
}

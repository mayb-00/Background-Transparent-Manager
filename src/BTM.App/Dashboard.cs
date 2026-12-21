using BTM.Core;
using System.Text;

namespace BTM.App;

internal enum ManagementAction { Preview, Enable, Restore, Recover }

// Presentation snapshot only. All commands repeat their own live checks.
internal sealed record Dashboard(string Status, ManagementAction Action, SessionHint Session = SessionHint.None,
    ShortcutState? Shortcut = null, bool? LaunchSaved = null, bool? PreservedSaved = null, bool? KeepSaved = null,
    SessionSummary[]? History = null, bool CanLaunch = false, string? ExpectedVersion = null)
{
    internal static Dashboard Read(AppSnapshot scan)
    {
        var profile = LabProfile.Current;
        if (profile == null) return new("只读扫描", ManagementAction.Preview);
        if (profile.Host != null && scan.Install.State == Installation.Verified && scan.Install.Version != profile.Version)
            return new("只读 · 版本需核对", ManagementAction.Preview, ExpectedVersion: profile.Version);
        if (!profile.CanManage || !profile.Eligible(scan)) return new("只读 · 尚未核准", ManagementAction.Preview);
        Backup? saved;
        try { saved = new MachineJournal().Load(); }
        catch (Exception e) when (e is not OutOfMemoryException) { return new("管理记录无法读取", ManagementAction.Preview); }
        bool clear = scan.Enabled == 0 && scan.Uncertain == 0 && scan.Warnings.Length == 0 && scan.ServicesRunning == 0;
        var result = saved?.Phase switch
        {
            Phase.Managed => new Dashboard(clear ? "已限制自启" : "启动配置需复核", ManagementAction.Restore),
            Phase.Applying or Phase.Restoring => new Dashboard("恢复未完成", ManagementAction.Recover),
            _ => new Dashboard("尚未管理", ManagementAction.Enable)
        };
        bool canLaunch = result.Action == ManagementAction.Restore && SessionPolicy.Block(scan, true) == null &&
            (scan.Processes.Length == 0 || ManagedSession.Candidate(profile, scan) ||
             (profile.Host != null && profile.LaunchId != null && PreservedStart.CanInspect(profile.Session, scan.Processes, false)));
        result = result with { CanLaunch = canLaunch, Session = LaunchSlot.Peek(profile.LaunchScope) };
        if (profile.LaunchId is not string id) return result;
        ShortcutState? shortcut = null;
        try { shortcut = DesktopShortcuts.For(profile).Inspect(); }
        catch (Exception e) when (e is not OutOfMemoryException) { /* Independent of scan and management state. */ }
        if (profile.Host == null) return result with { Shortcut = shortcut };
        return result with
        {
            Shortcut = shortcut,
            LaunchSaved = new LaunchPreferenceStore(id).HasRecord(),
            PreservedSaved = new LaunchPreferenceStore(id, PreferenceKind.Preserved).HasRecord(),
            KeepSaved = new LaunchPreferenceStore(id, PreferenceKind.Keep).HasRecord(),
            History = Recent(id)
        };
    }

    private static SessionSummary[]? Recent(string id)
    {
        try
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!Path.IsPathFullyQualified(local)) return null;
            var folder = new DirectoryInfo(Path.Combine(local, "BTM", "Sessions"));
            if (!folder.Exists) return [];
            if (folder.Attributes.HasFlag(FileAttributes.ReparsePoint) || folder.Parent!.Attributes.HasFlag(FileAttributes.ReparsePoint)) return null;
            var result = new List<SessionSummary>();
            foreach (var file in folder.EnumerateFiles("*.log").Where(f => Guid.TryParseExact(Path.GetFileNameWithoutExtension(f.Name), "N", out _))
                .OrderByDescending(f => f.LastWriteTimeUtc).Take(32))
            {
                if (file.Attributes.HasFlag(FileAttributes.ReparsePoint) || file.Length is <= 0 or > 131072) continue;
                try
                {
                    using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    var data = new byte[file.Length];
                    stream.ReadExactly(data);
                    if (stream.Length != data.Length) continue;
                    var summary = SessionSummary.Parse(Encoding.UTF8.GetString(data).TrimStart('\uFEFF'), id);
                    if (summary != null) result.Add(summary);
                    if (result.Count == 8) break;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            }
            return [.. result];
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return null; }
    }
}

using BTM.Core;
using Microsoft.Win32;
using System.Diagnostics;

namespace BTM.App;

internal sealed record InstalledApp(string Name, string Version, string? Candidate);
internal static class StudyInventory
{
    internal static readonly string[] Roots = new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }
        .Select(Environment.GetFolderPath).Where(Path.IsPathFullyQualified).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    private static bool Inside(string root, string path) => path.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase);
    internal static void CheckPath(string file)
    {
        if (!Path.IsPathFullyQualified(file) || !Roots.Any(root => Inside(root, file)) || file.IndexOf(':', 2) >= 0 ||
            !string.Equals(Path.GetFullPath(file), file, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException();
        string current = Path.GetPathRoot(file)!;
        foreach (var part in file[current.Length..].Split('\\'))
        {
            current = Path.Combine(current, part);
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException();
        }
    }
    private static string? Field(RegistryKey key, string name) => key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is string s &&
        s.Length <= 512 && !s.Any(char.IsControl) ? s.Trim() : null;
    internal static InstalledApp[] Discover()
    {
        var result = new List<InstalledApp>();
        foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
        foreach (var view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
        {
            using var parent = RegistryKey.OpenBaseKey(hive, view);
            using var root = parent.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
            if (root == null) continue;
            foreach (string name in root.GetSubKeyNames().Take(4096))
            {
                try
                {
                    using var item = root.OpenSubKey(name);
                    if (item == null || item.GetValue("SystemComponent") is 1 || Field(item, "DisplayName") is not { Length: > 0 } label) continue;
                    string? icon = Field(item, "DisplayIcon")?.Split(',')[0].Trim().Trim('"');
                    if (icon == null || !icon.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !Roots.Any(r => Inside(r, icon))) icon = null;
                    result.Add(new(label, Field(item, "DisplayVersion") ?? "—", icon));
                }
                catch (Exception ex) when (ex is not OutOfMemoryException) { /* inaccessible entry */ }
            }
        }
        return result.Distinct().OrderBy(a => a.Name).ToArray();
    }
    internal static StudyRule Generate(string path, string name)
    {
        CheckPath(path);
        if (!path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException();
        var root = Roots.Single(r => Inside(r, path));
        var folder = Path.GetRelativePath(root, Path.GetDirectoryName(path)!);
        using var file = File.OpenRead(path);
        string signer = WindowsApi.VerifiedSigner(path) ?? throw new InvalidDataException("签名未核验。");
        var version = FileVersionInfo.GetVersionInfo(path).FileVersion ?? "未知";
        var card = new StudyRule(1, name, folder, signer, version, [new(Path.GetFileName(path), Role.Main, "候选主程序")], []);
        card.Validate();
        return card;
    }
    internal static int Parent(Process process) => ObservedParent.Read(process);
    private static ParentHint ParentKind(int id, long child, int session)
    {
        if (id <= 0) return ParentHint.Unknown;
        try
        {
            using var parent = Process.GetProcessById(id);
            _ = parent.SafeHandle;
            if (parent.SessionId != session || parent.StartTime.ToUniversalTime().Ticks >= child ||
                parent.MainModule?.FileName is not string file || parent.HasExited) return ParentHint.Unknown;
            if (string.Equals(file, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"),
                StringComparison.OrdinalIgnoreCase)) return ParentHint.Shell;
            if (Path.GetFileName(file).Equals("BTM.exe", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(file, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)) return ParentHint.Manager;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { }
        return ParentHint.Unknown;
    }
    internal static ObservedProcess Observe(Process p, Role role, string label, string expected)
    {
        _ = p.SafeHandle;
        if (!string.Equals(p.MainModule?.FileName, expected, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException();
        int parent = Parent(p);
        long created = p.StartTime.ToUniversalTime().Ticks;
        var item = new ObservedProcess(p.Id, created, parent, role, label,
            p.PrivateMemorySize64, p.TotalProcessorTime.Ticks, p.MainWindowHandle != 0,
            role == Role.Main ? ParentKind(parent, created, p.SessionId) : ParentHint.Unknown)
        { Io = ProcessIo.Read(p.SafeHandle) };
        if (p.HasExited) throw new InvalidDataException();
        return item;
    }
    private static int[]? Logins(string[] files)
    {
        var counts = new int[files.Length];
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
        using var approval = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run");
        if (key != null) foreach (var name in key.GetValueNames())
        {
            if (Field(key, name) is not string command) continue;
            int index = Array.FindIndex(files, path => command.Equals(path, StringComparison.OrdinalIgnoreCase) ||
                command.Equals($"\"{path}\"", StringComparison.OrdinalIgnoreCase) || command.StartsWith($"\"{path}\" ", StringComparison.OrdinalIgnoreCase));
            if (index < 0) continue;
            var raw = approval?.GetValue(name);
            if (raw != null && raw is not byte[]) return null;
            var state = Attribution.RunApproval(raw as byte[]);
            if (state == Startup.Unknown) return null;
            if (state == Startup.Enabled) counts[index]++;
        }
        return counts;
    }
    // Refresh the identity of an existing read-only card, never infer a new
    // component list or migrate permissions from a matching display name.
    internal static string? CheckVersion(StudyRule card) => FileVersionInfo.GetVersionInfo(Path.Combine(Locate(card), card.Main)).FileVersion;
    internal static StudyRule RefreshVersion(StudyRule card)
    {
        var folder = Locate(card);
        var main = Path.Combine(folder, card.Main);
        using var file = File.OpenRead(main);
        if (!WindowsApi.SignedBy(main, card.Publisher)) throw new InvalidDataException();
        var version = FileVersionInfo.GetVersionInfo(main).FileVersion;
        if (string.IsNullOrWhiteSpace(version) || version == "未知" || version == card.Version)
            throw new InvalidOperationException("未找到可更新的不同版本。");
        foreach (var component in card.Components)
        {
            var path = Path.Combine(folder, component.File);
            CheckPath(path);
            if (!WindowsApi.SignedBy(path, card.Publisher)) throw new InvalidDataException();
        }
        var next = card with { Version = version };
        next.Validate();
        return next;
    }
    internal static string Locate(StudyRule card)
    {
        card.Validate();
        var matches = new List<string>();
        foreach (var root in Roots)
        {
            string path = Path.Combine(root, card.Folder, card.Main);
            try { CheckPath(path); }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { continue; }
            if (WindowsApi.SignedBy(path, card.Publisher)) matches.Add(root);
        }
        if (matches.Count != 1) throw new InvalidDataException("安装不唯一或无法核验签名。");
        return Path.Combine(matches[0], card.Folder);
    }
    internal static StudyPoint Read(StudyRule card)
    {
        string folder = Locate(card);
        string? version = FileVersionInfo.GetVersionInfo(Path.Combine(folder, card.Main)).FileVersion;
        var paths = card.Components.Select(c => Path.Combine(folder, c.File)).ToArray();
        var files = paths.Select((path, i) => (path, i)).ToDictionary(x => x.path, x => x.i, StringComparer.OrdinalIgnoreCase);
        var hints = new Dictionary<int, PurposeHint[]>();
        bool complete = true;
        var items = new List<ObservedProcess>();
        ProcessBatch.Visit(paths, p =>
        {
            try
            {
                _ = p.SafeHandle;
                if (p.MainModule?.FileName is not string path) { complete = false; return; }
                if (!files.TryGetValue(path, out int index)) return;
                var component = card.Components[index];
                CheckPath(path);
                if (!hints.ContainsKey(index))
                {
                    using var pin = File.OpenRead(path);
                    if (!WindowsApi.SignedBy(path, card.Publisher)) { complete = false; return; }
                    var info = FileVersionInfo.GetVersionInfo(path);
                    hints[index] = ComponentContext.Hints(info.OriginalFilename, info.FileDescription);
                }
                items.Add(Observe(p, component.Role, component.Label, path));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { complete = false; }
        });
        var logins = Logins(paths);
        return new(DateTimeOffset.Now, [.. items], complete, logins?.Sum(), version)
        {
            ComponentSignals = [.. Enumerable.Range(0, paths.Length).Select(i =>
                new ComponentSignal(i + 1, logins?[i], hints.GetValueOrDefault(i) ?? []))]
        };
    }
    internal static StudyPoint Read(LabProfile profile) => FromSnapshot(new WindowsInventory(profile.Rule).Scan());
    internal static StudyPoint FromSnapshot(AppSnapshot scan)
    {
        bool complete = scan.Install.State == Installation.Verified && scan.Uncertain == 0 && scan.Warnings.Length == 0;
        var items = new List<ObservedProcess>();
        foreach (var target in scan.Processes)
        {
            using var p = Process.GetProcessById(target.Pid);
            items.Add(Observe(p, target.Role, target.Label, target.Path));
        }
        return new(DateTimeOffset.Now, [.. items], complete, complete ? scan.Enabled : null, scan.Install.Version);
    }
}

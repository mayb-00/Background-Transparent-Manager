using System.Diagnostics;
using System.Runtime.InteropServices;
using BTM.Core;
using Microsoft.Win32;

namespace BTM.App;

// One instance per scan. No persistent handles, event listeners, registry writes or subprocesses.
internal sealed class WindowsInventory(Rule rule)
{
    private readonly Dictionary<string, bool> verified = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> warnings = [];
    private Identity install = new(Installation.Uncertain, null, null, "");
    private const string RunPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string Services = @"SYSTEM\CurrentControlSet\Services\";

    public AppSnapshot Scan()
    {
        install = FindInstall();
        var entries = new List<Entry> {
            Read("登录启动",rule.Run.Value,"登录启动项",ScanRun),
            Read("计划任务",rule.Task.Path,"后台任务",ScanTask)
        };
        foreach (var service in rule.Services)
            entries.Add(Read("系统服务", service.Name, service.Label, () => ScanService(service)));
        var instances = FindProcesses();
        bool updateEvidence = false;
        if (LabProfile.Current is { } lab && lab.Rule == rule && install is { Root: not null, Version: not null } &&
            UpdateReason(lab.Session, install.Root, install.Version, instances) is string reason)
        {
            warnings.Add(reason);
            updateEvidence = reason != SessionPolicy.Unknown;
        }
        if (install.State == Installation.NotFound && (entries.Any(e => e.Status != Startup.Missing) || warnings.Count > 0))
            install = new(Installation.Uncertain, null, null, "存在未核验的组件或读取限制，无法确认是否已安装");
        var tested = install.State == Installation.Verified && rule.TestedVersions.Contains(install.Version);
        return new(DateTimeOffset.Now, rule.DisplayName, install, tested, [.. entries], instances, [.. warnings]) { UpdateEvidence = updateEvidence };
    }

    private static Entry Read(string kind, string name, string label, Func<(Startup status, string details, bool? running)> read)
    {
        try
        {
            var result = read();
            return new(kind, name, label, result.status, result.details, result.running);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return new(kind, name, label, Startup.Unknown, $"读取受限或格式异常（{e.GetType().Name}）");
        }
    }

    // Only local, absolute fixed-drive paths. Never resolve a network share from a registry value.
    private static bool Local(string? path) => !string.IsNullOrWhiteSpace(path) && path.Length >= 3 &&
        char.IsAsciiLetter(path[0]) && path[1..3] == @":\" && !path[2..].Contains(':') &&
        new DriveInfo(path[..3]).DriveType == DriveType.Fixed;

    private bool Trusted(string file)
    {
        if (!Local(file)) return false;
        if (verified.TryGetValue(file, out var result)) return result;
        for (var current = file; current != null; current = Path.GetDirectoryName(current))
            if (File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint)) return verified[file] = false;
        return verified[file] = WindowsApi.SignedBy(file, rule.Signer);
    }

    private Identity FindInstall()
    {
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var valid = new List<Identity>();
        var record = false;
        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                try
                {
                    using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                    using var key = baseKey.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + rule.UninstallKey);
                    if (key == null) continue;
                    record = true;
                    var root = (key.GetValue("InstallLocation") as string)?.Trim().Trim('"');
                    if (!Local(root))
                    {
                        var icon = (key.GetValue("DisplayIcon") as string)?.Split(',')[0].Trim().Trim('"');
                        if (Local(icon)) root = Path.GetDirectoryName(icon);
                    }
                    if (Local(root)) roots.Add(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root!)));
                }
                catch (Exception e) when (e is not OutOfMemoryException) { warnings.Add("部分卸载记录无法读取"); }
            }
        foreach (var folder in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 })
            roots.Add(Path.Combine(Environment.GetFolderPath(folder), rule.DefaultFolder));
        foreach (var root in roots)
        {
            var main = Path.Combine(root, rule.Main);
            try
            {
                if (!Trusted(main)) { warnings.Add("主程序签名或路径未通过核验"); continue; }
                var v = FileVersionInfo.GetVersionInfo(main).FileVersion;
                valid.Add(new(Installation.Verified, root, Version.TryParse(v, out _) ? v : null, "主程序路径及本地签名已核验"));
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { }
            catch (Exception e) when (e is not OutOfMemoryException) { warnings.Add("主程序路径或签名无法读取"); }
        }
        if (valid.Count == 1) return valid[0];
        if (valid.Count > 1) return new(Installation.Uncertain, null, null, "发现多个安装位置，未自动选择");
        if (record || warnings.Count > 0) return new(Installation.Uncertain, null, null, "安装记录不完整或程序身份尚未核验");
        return new(Installation.NotFound, null, null, "在已知位置未发现安装");
    }

    private string Target(string file)
    {
        if (install.Root == null || (file.Contains('{') && install.Version == null))
            throw new InvalidDataException("No verified installation");
        return Path.Combine(install.Root, file.Replace("{version}", install.Version));
    }

    private (Startup, string, bool?) ScanRun()
    {
        using var run = Registry.CurrentUser.OpenSubKey(RunPath);
        var value = run?.GetValue(rule.Run.Value);
        if (value == null) return (Startup.Missing, $"未设置常规登录启动项\nHKCU\\{RunPath}\\{rule.Run.Value}", null);
        var path = Target(rule.Run.Target);
        if (value is not string line || !Attribution.RunCommand(line, path, rule.Run.Arguments))
            return (Startup.Mismatch, "Run 的路径或参数与规则不符", null);
        if (!Trusted(path)) return (Startup.Unknown, "启动程序签名未核验", null);
        using var approved = Registry.CurrentUser.OpenSubKey(ApprovedPath);
        var approval = approved?.GetValue(rule.Run.Value);
        var status = approval is null or byte[]? Attribution.RunApproval((byte[]?)approval) : Startup.Unknown;
        var note = status switch { Startup.Disabled => "Windows 启动设置中已禁用", Startup.Unknown => "Windows 启动设置状态未识别", _ => "用户登录时可启动应用" };
        return (status, $"{note}\nHKCU\\{RunPath}\\{rule.Run.Value}\n{line}\n" + (approval == null ? "未见 StartupApproved 覆盖值，按 Run 配置显示" : "参考当前用户的 StartupApproved 状态"), null);
    }

    private (Startup, string, bool?) ScanTask()
    {
        object? scheduler = null, folder = null, task = null;
        try
        {
            scheduler = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true)!)!;
            ((dynamic)scheduler).Connect();
            folder = ((dynamic)scheduler).GetFolder(@"\");
            try { task = ((dynamic)folder).GetTask(rule.Task.Path); }
            catch (Exception e) when (e.HResult is unchecked((int)0x80070002) or unchecked((int)0x80070003))
            {
                return (Startup.Missing, "未找到该计划任务", null);
            }
            string xml = ((dynamic)task).Xml;
            bool enabled = ((dynamic)task).Enabled;
            var path = Target(rule.Task.Target);
            var parsed = TaskDescription.Read(xml, enabled, path, rule.Task.Arguments);
            if (parsed.Status == Startup.Mismatch) return (parsed.Status, parsed.Reason, null);
            if (!Trusted(path)) return (Startup.Unknown, "任务目标签名未核验", null);
            return (parsed.Status, $"{parsed.Reason}\n{path} {rule.Task.Arguments}", null);
        }
        finally
        {
            foreach (var obj in new[] { task, folder, scheduler })
                if (obj != null && Marshal.IsComObject(obj)) Marshal.ReleaseComObject(obj);
        }
    }

    private (Startup, string, bool?) ScanService(ServiceRule service)
    {
        using var key = Registry.LocalMachine.OpenSubKey(Services + service.Name);
        if (key == null) return (Startup.Missing, "未找到该服务", null);
        var image = key.GetValue("ImagePath") as string ?? "";
        var expected = Target(service.Target);
        if (service.Hosted)
        {
            using var parameters = key.OpenSubKey("Parameters");
            var dll = parameters?.GetValue("ServiceDll") as string;
            var hosts = new[] { Environment.SystemDirectory, Environment.GetFolderPath(Environment.SpecialFolder.SystemX86) };
            if (!hosts.Any(dir => new[] { "svchost", "svchost.exe" }.Any(exe =>
                Attribution.RunCommand(image, Path.Combine(dir, exe), "-k " + service.Name))) ||
                !string.Equals(dll, expected, StringComparison.OrdinalIgnoreCase))
                return (Startup.Mismatch, "宿主配置或服务 DLL 路径不匹配", null);
        }
        else if (!Attribution.RunCommand(image, expected, "")) return (Startup.Mismatch, "服务程序路径不匹配", null);
        if (!Trusted(expected)) return (Startup.Unknown, "服务文件签名未核验", null);
        var mode = key.GetValue("Start") is int start ? Attribution.ServiceMode(start) : Startup.Unknown;
        bool? running = WindowsApi.ServiceRunning(service.Name);
        if (running == null) warnings.Add(service.Label + "：运行状态未确认");
        var detail = mode switch
        {
            Startup.Enabled when key.GetValue("DelayedAutoStart") is 1 => "延迟自动启动",
            Startup.Enabled => "随系统自动启动",
            Startup.Manual => "手动启动，仍可被请求运行",
            Startup.Disabled => "已禁用",
            _ => "启动类型未识别"
        };
        var state = running switch { true => "运行中", false => "已停止", _ => "状态未知" };
        return (mode, $"{detail}  ·  {state}\n{image}" + (service.Hosted ? $"\nServiceDll：{expected}" : ""), running);
    }

    private string? UpdateReason(SessionRule session, string root, string version, Instance[] instances)
    {
        try
        {
            var config = new FileInfo(Path.Combine(root, session.Config));
            if (config.Length > 65536 || config.Attributes.HasFlag(FileAttributes.ReparsePoint)) return SessionPolicy.Unknown;
            var staged = Directory.EnumerateFileSystemEntries(root, session.Staged).Any();
            // Take a fresh snapshot after signature checks. A late candidate can veto
            // a previously idle/background-only result, never authorize an action.
            bool idle = instances.All(p => p.Role == Role.Background);
            bool updater = false;
            var updateNames = session.Updaters.Select(f => Path.GetFileNameWithoutExtension(f)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            ProcessBatch.Visit(idle ? session.Updaters.Concat(rule.Programs.Select(p => p.File)) : session.Updaters, p =>
            {
                if (updateNames.Contains(p.ProcessName)) updater = true;
                else if (!instances.Any(x => x.Pid == p.Id && string.Equals(Path.GetFileNameWithoutExtension(x.File),
                    p.ProcessName, StringComparison.OrdinalIgnoreCase))) warnings.Add("复查发现新组件，请重新检查。");
            });
            return SessionPolicy.UpdateReason(File.ReadAllText(config.FullName), rule.UninstallKey, version, staged, updater);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return SessionPolicy.Unknown; }
    }

    private Instance[] FindProcesses()
    {
        var matched = new Dictionary<int, Instance>();
        var programs = rule.Programs.ToLookup(x => Path.GetFileNameWithoutExtension(x.File), StringComparer.OrdinalIgnoreCase);
        try { ProcessBatch.Visit(rule.Programs.Select(x => x.File), Inspect); }
        catch (Exception e) when (e is not OutOfMemoryException) { warnings.Add("进程清单读取不完整"); }
        return [.. matched.Values.OrderBy(p => p.Role).ThenBy(p => p.Pid)];

        void Inspect(Process p)
        {
            foreach (var program in programs[p.ProcessName])
            {
                var name = Path.GetFileNameWithoutExtension(program.File);
                try
                {
                    var path = p.MainModule?.FileName;
                    if (path == null || install.Root == null) { warnings.Add($"{name}：同名进程归属不明"); continue; }
                    var target = Target(program.File);
                    if (!Attribution.Matches(path, target, Trusted))
                    {
                        warnings.Add($"{name}：同名进程的路径或签名不匹配，未计入"); continue;
                    }
                    if (!p.HasExited) matched[p.Id] = new(p.Id, name + ".exe", program.Role, program.Label, path);
                }
                catch (InvalidOperationException) { warnings.Add($"{name}：进程已变化，请刷新"); }
                catch (Exception e) when (e is not OutOfMemoryException) { warnings.Add($"{name}：无法核验部分进程"); }
            }
        }
    }
}

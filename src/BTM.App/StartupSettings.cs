using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using BTM.Core;
using Microsoft.Win32;

namespace BTM.App;

internal sealed class StartupSettings(LabProfile profile, Func<AppSnapshot, bool> authorize) : ISettings
{
    // The normal desktop build retains its VM-only policy. A dedicated trial build
    // may inject a narrower, machine-bound check without enabling the desktop UI.
    internal StartupSettings(LabProfile profile) : this(profile, profile.Eligible) { }
    internal Action? BeforeLoginWrite { get; init; }
    private Rule Rule => profile.Rule;
    private ServiceRule Service => Rule.Services.Single(s => s.Hosted);
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Approval = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private static string Digest(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
    private AppSnapshot Scan()
    {
        var scan = new WindowsInventory(Rule).Scan();
        if (!authorize(scan)) throw new InvalidOperationException("当前设备、账号或安装版本未获授权。");
        if (scan.Warnings.Length > 0) throw new InvalidOperationException(string.Join("\n", scan.Warnings));
        return scan;
    }
    private string Stamp(AppSnapshot scan) => string.Join('|', profile.Sid, scan.Install.Root, scan.Install.Version,
        Rule.Run.Value, Rule.Task.Path, Service.Name);
    public string Identity() => Stamp(Scan());
    public Plan Prepare()
    {
        var scan = Scan();
        if (Policy.Block(scan) is string reason) throw new InvalidOperationException(reason);
        if (scan.Entries.Any(e => e.Kind == "系统服务" && e.Name != Service.Name && (e.Status == Startup.Enabled || e.Running == true)))
            throw new InvalidOperationException("检测到其他自动服务或可能正在更新，暂不接管。");
        return Policy.Make(Stamp(scan), Read(Slot.Login), Read(Slot.Scheduled), Read(Slot.Preload));
    }
    private static void Expect(Setting found, Setting expected)
    {
        if (found != expected) throw new InvalidOperationException("配置已变化，未进行覆盖。");
    }
    public Setting Read(Slot slot) => Access(Scan(), slot, null, null);
    public void Replace(Slot slot, Setting expected, Setting next) => Access(Scan(), slot, expected, next);

    // Only a read-only session check can share its inventory between slots.
    // Each underlying registry, task or service value is still read directly.
    internal Setting ReadVerified(AppSnapshot scan, Slot slot)
    {
        if (!authorize(scan) || Policy.Block(scan) != null) throw new InvalidOperationException("会话核验状态已变化。");
        return Access(scan, slot, null, null);
    }

    private Setting Access(AppSnapshot scan, Slot slot, Setting? expected, Setting? next)
    {
        if (next != null && (scan.Processes.Any(p => p.Role is Role.Main or Role.Tray) || scan.Warnings.Length > 0 ||
            scan.Entries.Any(e => e.Kind == "系统服务" && e.Name != Service.Name && e.Running == true)))
            throw new InvalidOperationException("应用尚未退出、可能正在更新或状态不明，暂停修改。");
        var entry = scan.Entries.Single(e => e.Name == (slot switch
        {
            Slot.Login => Rule.Run.Value,
            Slot.Scheduled => Rule.Task.Path,
            Slot.Preload => Service.Name,
            _ => throw new InvalidDataException()
        }));
        if (entry.Status is Startup.Unknown or Startup.Mismatch) throw new InvalidDataException(entry.Details);
        if (slot == Slot.Login) return Login(scan.Install.Root!, expected, next);
        if (entry.Status == Startup.Missing && next == null) return new("missing", "");
        if (slot == Slot.Scheduled) return TaskValue(scan.Install.Root!, expected, next);
        var actual = ServiceValue(scan.Install.Root!);
        if (next != null)
        {
            Expect(actual, expected!);
            if ((actual.Value, next.Value) is not (("auto", "manual") or ("manual", "auto"))) throw new InvalidDataException();
            WindowsApi.SetAutomatic(Service.Name, next.Value == "auto", () => Expect(ServiceValue(scan.Install.Root!), actual));
        }
        return actual;
    }

    private Setting Login(string root, Setting? expected, Setting? next)
    {
        using var overrides = Registry.CurrentUser.OpenSubKey(Approval);
        var approval = overrides?.GetValue(Rule.Run.Value);
        if (approval != null && approval is not byte[]) throw new InvalidDataException("登录偏好无法核验");
        var bytes = (byte[]?)approval;
        var fingerprint = bytes == null ? "none" : Convert.ToHexString(bytes);
        using var key = Registry.CurrentUser.OpenSubKey(Run, next != null);
        var raw = key?.GetValue(Rule.Run.Value, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        var path = Path.Combine(root, Rule.Main);
        void Validate(string line)
        {
            if (!Attribution.RunCommand(line, path, Rule.Run.Arguments) || line.Length > 1024 || line.Any(char.IsControl))
                throw new InvalidDataException("登录值不是已核验的原始命令，停止操作");
        }
        var state = new Setting("absent", fingerprint);
        if (raw != null)
        {
            var kind = key!.GetValueKind(Rule.Run.Value);
            if (raw is not string line || kind is not (RegistryValueKind.String or RegistryValueKind.ExpandString)) throw new InvalidDataException("未知登录值类型");
            Validate(line);
            state = new(Attribution.RunApproval(bytes) switch
            {
                Startup.Enabled => ((int)kind) + ":" + line,
                Startup.Disabled => "disabled",
                _ => throw new InvalidDataException("启动偏好未知")
            }, fingerprint);
        }
        if (next != null)
        {
            Expect(state, expected!);
            if (key == null) throw new InvalidOperationException("Run 键已被移除");
            if (next.Value == "absent" && raw != null && state.Value != "disabled")
            {
                BeforeLoginWrite?.Invoke();
                key.DeleteValue(Rule.Run.Value, true);
            }
            else if (raw == null && next.Value.Length > 2 && next.Value[1] == ':' && next.Value[0] is '1' or '2')
            {
                var line = next.Value[2..]; Validate(line);
                key.SetValue(Rule.Run.Value, line, (RegistryValueKind)(next.Value[0] - '0'));
            }
            else throw new InvalidDataException("不支持该登录项变化");
            key.Flush();
        }
        return state;
    }

    internal string TaskXml() => WithTask(task => (string)((dynamic)task).Xml);

    private T WithTask<T>(Func<object, T> use)
    {
        object? scheduler = null, folder = null, task = null;
        try
        {
            scheduler = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true)!)!;
            ((dynamic)scheduler).Connect();
            folder = ((dynamic)scheduler).GetFolder(@"\");
            task = ((dynamic)folder).GetTask(Rule.Task.Path);
            return use(task);
        }
        finally
        {
            foreach (var obj in new[] { task, folder, scheduler }) if (obj != null && Marshal.IsComObject(obj)) Marshal.ReleaseComObject(obj);
        }
    }

    private Setting TaskValue(string root, Setting? expected, Setting? next) =>
        WithTask(task =>
        {
            string xml = ((dynamic)task).Xml;
            bool enabled = ((dynamic)task).Enabled;
            var parsed = TaskDescription.Read(xml, enabled, Path.Combine(root, Rule.Task.Target), Rule.Task.Arguments);
            var value = parsed.Status switch
            {
                Startup.Enabled => "enabled",
                Startup.Disabled => "disabled",
                Startup.Manual => "manual",
                _ => throw new InvalidDataException(parsed.Reason)
            };
            // Ignore only the task-level Enabled bit. Per-trigger settings remain part of the fingerprint.
            var document = XElement.Parse(xml);
            var ns = document.Name.Namespace;
            document.Element(ns + "Settings")?.Element(ns + "Enabled")?.Remove();
            var actual = new Setting(value, Digest(document.ToString(SaveOptions.DisableFormatting)));
            if (next != null)
            {
                Expect(actual, expected!);
                if ((value, next.Value) is not (("enabled", "disabled") or ("disabled", "enabled"))) throw new InvalidDataException();
                ((dynamic)task).Enabled = next.Value == "enabled";
            }
            return actual;
        });

    private Setting ServiceValue(string root)
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + Service.Name) ?? throw new IOException("服务已移除");
        using var parameters = key.OpenSubKey("Parameters");
        var dll = parameters?.GetValue("ServiceDll") as string;
        var delay = key.GetValue("DelayedAutoStart");
        if (delay is not (null or 0) || !string.Equals(dll, Path.Combine(root, Service.Target.Replace("{version}", profile.Version)), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("服务延迟设置或 DLL 不在已核准范围");
        var mode = key.GetValue("Start") switch { 2 => "auto", 3 => "manual", 4 => "disabled", _ => throw new InvalidDataException("未知服务启动类型") };
        return new(mode, Digest(string.Join('|', key.GetValue("ImagePath"), dll, key.GetValue("ObjectName"), key.GetValue("Type"), delay)));
    }
}

using System.Diagnostics;
using System.Reflection;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace BTM.App;

internal static class NativeWatchLogin
{
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Approval = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string NativeName = "BTM.NativeWatch";
    private const string LifeName = "BTM.LifeDesk";
    private enum State { Missing, Exact, Conflict }

    internal static bool Registered() => IsRegistered(NativeName);
    internal static bool LifeRegistered() => IsRegistered(LifeName);

    private static bool IsRegistered(string name)
    {
        string command = Command(name);
        using var key = Registry.CurrentUser.OpenSubKey(Run);
        return key != null && Read(key, name, command) switch
        {
            State.Missing => false,
            State.Exact => true,
            _ => throw new InvalidOperationException("登录登记冲突。")
        };
    }

    // Only called after explicit confirmation in the main UI.
    internal static void Change(bool enable) => SetRegistration(NativeName, enable);
    internal static void ChangeLife(bool enable) => SetRegistration(LifeName, enable);

    private static void SetRegistration(string name, bool enable)
    {
        string command = Command(name);
        using var key = enable ? Registry.CurrentUser.CreateSubKey(Run) : Registry.CurrentUser.OpenSubKey(Run, writable: true);
        if (key == null)
        {
            if (!enable) return;
            throw new IOException("无法打开当前用户的登录启动项。");
        }

        State before = Read(key, name, command);
        if (before == State.Conflict)
            throw new InvalidOperationException("同名登录启动项与当前安装不符，未作更改。");
        State expected = enable ? State.Exact : State.Missing;
        if (before == expected) return;
        if (enable)
        {
            if (name == LifeName) RequireNoLifeOverride();
            key.SetValue(name, command, RegistryValueKind.String);
        }
        else key.DeleteValue(name);
        if (Read(key, name, command) != expected)
            throw new IOException("登录启动项回读不符，请核对系统设置。");
    }

    // Query existence only: even malformed or unknown overrides belong to Windows.
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int RegGetValueW(SafeRegistryHandle key, string subKey, string name,
        uint flags, nint type, nint data, nint size);

    private static void RequireNoLifeOverride()
    {
        const uint anyTypeNoExpand = 0x0000ffff | 0x10000000;
        using var user = Registry.CurrentUser.Handle;
        int error = RegGetValueW(user, Approval, LifeName, anyTypeNoExpand, 0, 0, 0);
        if (error == 0)
            throw new InvalidOperationException("系统已有同名启动审批设置，请在 Windows 中核对，未登记。");
        if (error != 2) // Only ERROR_FILE_NOT_FOUND proves absence.
            throw new IOException($"无法核对系统启动审批设置（{error}），未登记。");
    }

    // Read type and raw bytes together. Do not expand variables, normalize malformed
    // strings or mistake an unsupported registry type for an absent value.
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int RegQueryValueExW(SafeRegistryHandle key, string name, nint reserved,
        out uint type, [Out] byte[] data, ref uint size);

    private static State Read(RegistryKey key, string name, string command)
    {
        byte[] expected = Encoding.Unicode.GetBytes(command + '\0');
        byte[] actual = new byte[expected.Length];
        uint size = (uint)actual.Length;
        int error = RegQueryValueExW(key.Handle, name, 0, out uint type, actual, ref size);
        return error switch
        {
            2 => State.Missing, // ERROR_FILE_NOT_FOUND
            0 when type == 1 && size == expected.Length && actual.AsSpan().SequenceEqual(expected) => State.Exact,
            0 or 234 => State.Conflict, // wrong type/content or ERROR_MORE_DATA
            _ => throw new IOException($"无法核对登录启动项（{error}）。")
        };
    }

    private static string Command(string entryName)
    {
        var invalid = new InvalidOperationException("仅支持固定安装目录中的独立发布版 BTM.exe。");
        string exe = Environment.ProcessPath ?? throw invalid;
        string command = entryName switch
        {
            NativeName => $"\"{exe}\" --native-watch",
            LifeName => $"\"{exe}\" --lifecycle-tray",
            _ => throw invalid
        };
        if (command.Length >= 260 || exe.Contains('%') || !Path.IsPathFullyQualified(exe) ||
            Path.GetPathRoot(exe)?.Length != 3 || Path.GetFullPath(exe) != exe ||
            Path.GetFileName(exe) != "BTM.exe" || Assembly.GetEntryAssembly() != typeof(NativeWatchLogin).Assembly)
            throw invalid;

        string dir = Path.GetDirectoryName(exe) ?? throw invalid;
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if ((dir != Path.Combine(local, "Programs", "BTM") && dir != Path.Combine(programs, "BTM")) ||
            new DriveInfo(dir).DriveType != DriveType.Fixed)
            throw invalid;
        for (DirectoryInfo? p = new(dir); p != null; p = p.Parent)
            if (!p.Exists || p.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw invalid;

        string LocalFile(string name)
        {
            string path = Path.Combine(dir, name);
            if (!File.Exists(path) || File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) throw invalid;
            return path;
        }

        using var file = File.OpenRead(LocalFile("BTM.exe"));
        using var pe = new PEReader(file);
        if (pe.PEHeaders.PEHeader?.Subsystem != Subsystem.WindowsGui || pe.PEHeaders.IsDll ||
            typeof(NativeWatchLogin).Assembly.Location != LocalFile("BTM.dll") ||
            typeof(object).Assembly.Location != LocalFile("System.Private.CoreLib.dll") ||
            typeof(Form).Assembly.Location != LocalFile("System.Windows.Forms.dll"))
            throw invalid;

        // A framework-dependent apphost also has an .exe. Require the running
        // desktop runtime and native hosting chain to come from this installation.
        using var config = JsonDocument.Parse(File.ReadAllBytes(LocalFile("BTM.runtimeconfig.json")));
        var options = config.RootElement.GetProperty("runtimeOptions");
        if (options.TryGetProperty("framework", out _) || options.TryGetProperty("frameworks", out _) ||
            !options.TryGetProperty("includedFrameworks", out var included) ||
            !included.EnumerateArray().Any(f => f.GetProperty("name").GetString() == "Microsoft.WindowsDesktop.App"))
            throw invalid;
        LocalFile("BTM.deps.json");
        LocalFile("BTM.Core.dll");
        using var process = Process.GetCurrentProcess();
        var modules = process.Modules.Cast<ProcessModule>().Select(m => m.FileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (string name in new[] { "hostfxr.dll", "hostpolicy.dll", "coreclr.dll" })
            if (!modules.Contains(LocalFile(name))) throw invalid;
        return command;
    }
}

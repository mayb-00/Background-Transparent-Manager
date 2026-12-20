using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace BTM.App;

internal enum ShortcutState { Missing, Owned, StaleTarget, Conflict }

// The UI supplies only a fixed, per-user destination and a registered application ID.
// A receipt is not launch authorization. It only proves which bytes BTM may remove.
[SupportedOSPlatform("windows")]
internal sealed class ShortcutStore(string desktop, string state, string fileName, string target, string appId, string scope)
{
    private const int MaxLinkBytes = 65536, MaxReceiptBytes = 8192;
    private const uint GenericRead = 0x80000000, DeleteAccess = 0x00010000;
    private const uint ShareRead = 1, OpenExisting = 3, OpenReparsePoint = 0x00200000, BackupSemantics = 0x02000000;
    private const int FileDispositionInfo = 4, FileAttributeTagInfo = 9;
    private string ReceiptPath => Path.Combine(state, "shortcut-" + appId + ".json");
    internal string LinkPath => Path.Combine(desktop, fileName);
    private sealed record Receipt(string Link, string Target, string Hash);

    internal ShortcutState Inspect() => Locked(InspectCore);

    internal void Create() => Locked(() =>
    {
        if (InspectCore() != ShortcutState.Missing)
            throw new InvalidOperationException("该位置已有文件或记录冲突，未覆盖任何快捷方式。");
        CheckDirectory(Path.GetDirectoryName(target)!, mayBeMissing: false);
        if (!File.Exists(target)) throw new InvalidOperationException("当前管家程序已不在原位置，未创建快捷方式。");
        Directory.CreateDirectory(state);
        CheckDirectories();
        var temp = Path.Combine(state, Guid.NewGuid().ToString("N"));
        string link = temp + ".lnk", record = temp + ".json";
        try
        {
            ShellShortcut.WriteVerified(link, target, "--launch " + appId);
            string hash = ReadHash(link) ?? throw new InvalidDataException("无法回读新快捷方式。");
            // Record first. If publishing fails or BTM exits early, a receipt
            // without a matching link never grants permission to remove a file.
            using (var file = new FileStream(record, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(file, new Receipt(LinkPath, target, hash));
                file.Flush(flushToDisk: true);
            }
            File.Move(record, ReceiptPath, overwrite: true);
            File.Move(link, LinkPath, overwrite: false);
            return true;
        }
        finally
        {
            File.Delete(record);
            File.Delete(link);
        }
    });

    internal void Remove() => Locked(() =>
    {
        CheckDirectories();
        if (InspectCore() is not (ShortcutState.Owned or ShortcutState.StaleTarget) || ReadReceipt() is not { } receipt)
            throw new InvalidOperationException("无法确认这是未改动的受管快捷方式，未移除文件。");
        // Read and delete the *same* file object. Refuse concurrent writers or
        // renames, never follow a link reparse point, and never delete by name.
        using var file = OpenRegular(LinkPath, DeleteAccess) ?? throw new IOException("快捷方式已不在原位置。");
        if (Hash(file) != receipt.Hash)
            throw new InvalidOperationException("快捷方式已变化，未移除。");
        byte delete = 1;
        if (!SetFileInformationByHandle(file.SafeFileHandle, FileDispositionInfo, ref delete, 1))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        // Retain the small receipt: the absence of the exact link is harmless.
        return true;
    });

    private ShortcutState InspectCore()
    {
        CheckDirectories();
        try
        {
            var receipt = ReadReceipt();
            var hash = ReadHash(LinkPath);
            if (hash == null) return ShortcutState.Missing;
            if (receipt == null || hash != receipt.Hash) return ShortcutState.Conflict;
            return string.Equals(target, receipt.Target, StringComparison.OrdinalIgnoreCase) ? ShortcutState.Owned : ShortcutState.StaleTarget;
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException) { return ShortcutState.Conflict; }
    }

    private Receipt? ReadReceipt()
    {
        using var file = OpenRegular(ReceiptPath);
        if (file == null) return null;
        if (file.Length is 0 or > MaxReceiptBytes) throw new InvalidDataException("快捷方式记录大小无效。");
        var value = JsonSerializer.Deserialize<Receipt>(file, new JsonSerializerOptions { AllowDuplicateProperties = false });
        if (value is not { Hash.Length: 64, Target.Length: > 0 } || !value.Hash.All(Uri.IsHexDigit) ||
            !string.Equals(LinkPath, value.Link, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("快捷方式记录与当前位置不符。");
        return value;
    }

    private static string? ReadHash(string path)
    {
        using var file = OpenRegular(path);
        return file == null ? null : Hash(file);
    }

    private static string Hash(FileStream file) => file.Length is > 0 and <= MaxLinkBytes
        ? Convert.ToHexString(SHA256.HashData(file)) : throw new InvalidDataException("快捷方式大小无效。");

    private static FileStream? OpenRegular(string path, uint additionalAccess = 0)
    {
        var handle = OpenFile(path, GenericRead | additionalAccess, ShareRead, IntPtr.Zero, OpenExisting,
            OpenReparsePoint | BackupSemantics, IntPtr.Zero);
        try
        {
            if (handle.IsInvalid)
            {
                int error = Marshal.GetLastWin32Error();
                if (error is 2 or 3) { handle.Dispose(); return null; }
                throw new Win32Exception(error);
            }
            if (!GetFileInformationByHandleEx(handle, FileAttributeTagInfo, out var tag, 8))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            if ((tag.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
                throw new InvalidDataException("不是普通文件。");
            return new FileStream(handle, FileAccess.Read);
        }
        catch { handle.Dispose(); throw; }
    }

    private void CheckDirectories()
    {
        if (!string.Equals(Path.GetPathRoot(desktop), Path.GetPathRoot(state), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("桌面与本地记录不在同一磁盘，未修改快捷方式。");
        CheckDirectory(desktop, mayBeMissing: false);
        CheckDirectory(state, mayBeMissing: true);
    }

    internal static void CheckDirectory(string path, bool mayBeMissing)
    {
        if (!Path.IsPathFullyQualified(path) || Path.GetPathRoot(path) is not { Length: 3 } root ||
            new DriveInfo(root).DriveType != DriveType.Fixed)
            throw new InvalidOperationException("只支持本地固定磁盘上的普通目录。");
        for (var current = new DirectoryInfo(path); current != null; current = current.Parent)
        {
            try
            {
                var attr = File.GetAttributes(current.FullName);
                if ((attr & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory)
                    throw new InvalidOperationException("目录经过重定向或不是普通目录，未修改快捷方式。");
            }
            catch (Exception ex) when (mayBeMissing && ex is (FileNotFoundException or DirectoryNotFoundException)) { }
        }
    }

    private T Locked<T>(Func<T> action)
    {
        using var gate = new Mutex(false, @"Global\BTM.P2.Shortcut." + scope);
        try
        {
            if (!gate.WaitOne(1000)) throw new InvalidOperationException("正在管理此快捷方式，请稍后重试。");
        }
        catch (AbandonedMutexException) { /* Inspect the files again. */ }
        try { return action(); }
        finally { gate.ReleaseMutex(); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AttributeTag { internal FileAttributes Attributes; internal uint Tag; }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle OpenFile(string path, uint access, uint share, IntPtr security,
        uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int infoClass, out AttributeTag info, uint size);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle handle, int infoClass, ref byte info, uint size);
}

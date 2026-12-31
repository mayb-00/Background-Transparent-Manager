using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace BTM.App;

internal static class PreferenceStore
{
    private const int MaxBytes = 4096;
    private const uint ReadAccess = 0x80000000, WriteAccess = 0x40000000, DeleteAccess = 0x10000;
    private const uint ReadAttributes = 0x80, OpenReparsePoint = 0x00200000, BackupSemantics = 0x02000000;
    private const int FileRenameInfo = 3, FileDispositionInfo = 4;

    private enum Operation { Load, Create, Remove }

    internal static byte[]? Load(string app) => WithSlot(app, Operation.Load, path =>
    {
        using var file = Open(path, ReadAccess, FileShare.Read, FileMode.Open);
        return file == null ? null : Read(file);
    });

    internal static void Create(string app, byte[] raw)
    {
        CheckLength(raw.Length);
        WithSlot(app, Operation.Create, path =>
        {
            string temp = Path.Combine(Path.GetDirectoryName(path)!, Path.GetRandomFileName());
            using var file = Open(temp, WriteAccess | ReadAttributes | DeleteAccess, FileShare.None, FileMode.CreateNew)!;
            try
            {
                RandomAccess.Write(file, raw, 0);
                RandomAccess.FlushToDisk(file);
                CheckFile(file);
                Publish(file, path);
            }
            catch
            {
                Delete(file);
                throw;
            }
            return null;
        });
    }

    internal static void Remove(string app, byte[] exact)
    {
        CheckLength(exact.Length);
        WithSlot(app, Operation.Remove, path =>
        {
            using var file = Open(path, ReadAccess | DeleteAccess, FileShare.None, FileMode.Open)
                ?? throw new FileNotFoundException();
            if (!Read(file).AsSpan().SequenceEqual(exact))
                throw new IOException("偏好记录已变化，未删除。");
            Delete(file);
            return null;
        });
    }

    // Walk from the root without following reparse points. Keep every directory
    // open without delete sharing until the slot operation has finished.
    private static byte[]? WithSlot(string app, Operation operation, Func<string, byte[]?> action)
    {
        string name = app switch
        {
            "ldplayer" => "ldplayer.bin",
            "douyin" => "douyin.bin",
            "life-bilibili" => "life-bilibili.bin",
            "life-bilibili-login" => "life-bilibili-login.bin",
            "life-qqmusic" => "life-qqmusic.bin",
            "life-netease-music" => "life-netease-music.bin",
            "life-iqiyi" => "life-iqiyi.bin",
            "life-qqlive" => "life-qqlive.bin",
            "life-thunder" => "life-thunder.bin",
            "life-thunder-links" => "life-thunder-links.bin",
            _ => throw new ArgumentOutOfRangeException(nameof(app))
        };
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.DoNotVerify);
        if (!Path.IsPathFullyQualified(local) || Path.GetPathRoot(local) is not { Length: 3 } root ||
            new DriveInfo(root).DriveType != DriveType.Fixed)
            throw new IOException("本地应用数据目录无效。");

        string folder = Path.Combine(local, "BTM-PreferenceTrials");
        var parents = new Stack<string>();
        for (var dir = new DirectoryInfo(folder); dir != null; dir = dir.Parent)
            parents.Push(dir.FullName);
        var handles = new Stack<SafeFileHandle>();
        try
        {
            while (parents.TryPop(out string? current))
            {
                if (operation == Operation.Create && parents.Count == 0) Directory.CreateDirectory(current);
                var handle = Open(current, ReadAttributes, FileShare.Read | FileShare.Write, FileMode.Open);
                if (handle == null)
                {
                    if (operation == Operation.Load) return null;
                    throw new DirectoryNotFoundException();
                }
                handles.Push(handle);
                if ((Info(handle).Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory)
                    throw new InvalidDataException("偏好记录目录不是普通目录。");
            }
            return action(Path.Combine(folder, name));
        }
        finally
        {
            while (handles.TryPop(out var handle)) handle.Dispose();
        }
    }

    private static SafeFileHandle? Open(string path, uint access, FileShare share, FileMode mode)
    {
        var file = CreateFileW(path, access, share, IntPtr.Zero, mode, OpenReparsePoint | BackupSemantics, IntPtr.Zero);
        if (!file.IsInvalid) return file;
        int error = Marshal.GetLastWin32Error();
        file.Dispose();
        if (mode == FileMode.Open && error is 2 or 3) return null;
        throw new Win32Exception(error);
    }

    private static void CheckLength(long length)
    {
        if (length is < 0 or > MaxBytes) throw new InvalidDataException("偏好记录长度无效。");
    }

    private static void CheckFile(SafeFileHandle file)
    {
        var info = Info(file);
        if (info.Links != 1 || (info.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            throw new InvalidDataException("偏好记录不是独立普通文件。");
    }

    private static byte[] Read(SafeFileHandle file)
    {
        CheckFile(file);
        long length = RandomAccess.GetLength(file);
        CheckLength(length);
        var bytes = new byte[length];
        for (int offset = 0; offset < bytes.Length;)
        {
            int count = RandomAccess.Read(file, bytes.AsSpan(offset), offset);
            if (count == 0) throw new EndOfStreamException();
            offset += count;
        }
        CheckFile(file);
        return bytes;
    }

    private static void Publish(SafeFileHandle file, string path)
    {
        // FILE_RENAME_INFO: leave ReplaceIfExists and RootDirectory zero.
        // The aligned HANDLE is followed by a DWORD byte count and UTF-16 name.
        int lengthOffset = 2 * IntPtr.Size;
        int nameOffset = lengthOffset + sizeof(uint);
        int length = Encoding.Unicode.GetByteCount(path);
        var info = new byte[nameOffset + length + sizeof(char)];
        BitConverter.TryWriteBytes(info.AsSpan(lengthOffset), length);
        Encoding.Unicode.GetBytes(path, info.AsSpan(nameOffset));
        if (!SetFileInformationByHandle(file, FileRenameInfo, info, info.Length))
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    private static void Delete(SafeFileHandle file)
    {
        if (!SetFileInformationByHandle(file, FileDispositionInfo, [1], 1))
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    private static FileInfoNative Info(SafeFileHandle file) => GetFileInformationByHandle(file, out var info)
        ? info : throw new Win32Exception(Marshal.GetLastWin32Error());

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInfoNative
    {
        internal FileAttributes Attributes;
        internal System.Runtime.InteropServices.ComTypes.FILETIME Created, Accessed, Written;
        internal uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, FileShare share, IntPtr security,
        FileMode mode, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out FileInfoNative info);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle file, int kind, byte[] info, int size);
}

using BTM.Core;
using Microsoft.Win32.SafeHandles;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace BTM.App;

internal static class StudyProbe
{
    private const int MiB = 1024 * 1024;

    internal static StudyMatch Check(StudyPin pin, string version, CancellationToken cancellation)
    {
        try
        {
            if (cancellation.IsCancellationRequested || pin is null || !pin.Valid()) return StudyMatch.Unknown;
            var root = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles,
                Environment.SpecialFolderOption.DoNotVerify);
            if (!Path.IsPathFullyQualified(root) || !char.IsAsciiLetter(root[0]) || root[1..3] != @":\" ||
                new DriveInfo(root[..3]).DriveType != DriveType.Fixed) return StudyMatch.Unknown;

            string Resolve(string relative) => Path.Combine(root, relative.Replace('/', '\\'));
            var entry = Resolve(pin.Entry);
            using var exe = Open(entry);
            var before = Snapshot(exe, 512 * MiB);
            var info = FileVersionInfo.GetVersionInfo(entry);
            if ((info.FileMajorPart | info.FileMinorPart | info.FileBuildPart | info.FilePrivatePart) == 0)
                return StudyMatch.Unknown;
            var actual = FormattableString.Invariant(
                $"{info.FileMajorPart}.{info.FileMinorPart}.{info.FileBuildPart}.{info.FilePrivatePart}");
            var image = Digest(exe, before.Length, cancellation);
            cancellation.ThrowIfCancellationRequested();
            string? resourceHash = null;
            if (pin.Resource is { } relative)
            {
                var path = Resolve(relative);
                using var resource = Open(path);
                var stamp = Snapshot(resource, 96 * MiB);
                resourceHash = Digest(resource, stamp.Length, cancellation);
                Verify(path, resource, stamp);
            }
            Verify(entry, exe, before);
            return pin.Compare(version, actual, image, resourceHash);
        }
        catch (Exception) { return StudyMatch.Unknown; }
    }

    private static SafeFileHandle Open(string path)
    {
        var current = Path.GetPathRoot(path)!;
        if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) throw new IOException();
        foreach (var part in path[current.Length..].Split('\\'))
        {
            current = Path.Combine(current, part);
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) throw new IOException();
        }

        var file = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
            FileOptions.SequentialScan);
        try
        {
            var final = new StringBuilder(path.Length + 5);
            var count = GetFinalPathNameByHandleW(file, final, (uint)final.Capacity, 0);
            if (count == 0 || count >= final.Capacity ||
                !string.Equals(final.ToString(), @"\\?\" + path, StringComparison.OrdinalIgnoreCase))
                throw new IOException();
            return file;
        }
        catch { file.Dispose(); throw; }
    }

    // Bound the work even if an updater keeps appending to the file.
    private static string Digest(SafeFileHandle file, long length, CancellationToken cancellation)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[64 * 1024];
        for (long offset = 0; offset < length;)
        {
            cancellation.ThrowIfCancellationRequested();
            int count = RandomAccess.Read(file, buffer.AsSpan(0, (int)Math.Min(buffer.Length, length - offset)), offset);
            if (count == 0) throw new EndOfStreamException();
            hash.AppendData(buffer, 0, count);
            offset += count;
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private readonly record struct Stamp(uint Volume, uint High, uint Low, long Length, long Written);

    private static Stamp Snapshot(SafeFileHandle file, long limit)
    {
        if (!GetFileInformationByHandle(file, out var info) || (info.IndexHigh | info.IndexLow) == 0 ||
            (info.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0 ||
            info.Links != 1 || info.SizeHigh != 0 || info.SizeLow == 0 || info.SizeLow > limit) throw new IOException();
        return new(info.Volume, info.IndexHigh, info.IndexLow, info.SizeLow,
            ((long)info.Written.dwHighDateTime << 32) | (uint)info.Written.dwLowDateTime);
    }

    // Check both in-place writes and replacement by rename without locking out updates.
    private static void Verify(string path, SafeFileHandle file, Stamp before)
    {
        using var current = Open(path);
        if (Snapshot(file, before.Length) != before || Snapshot(current, before.Length) != before)
            throw new IOException();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInfoNative
    {
        public FileAttributes Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME Created, Accessed, Written;
        public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out FileInfoNative info);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle file, StringBuilder path, uint size, uint flags);
}

using System.Security.Cryptography;

namespace BTM.Core;

// The host owns one exclusive, verified, non-append file and an independent recovery receipt.
// Never use on untrusted streams. No paths, file discovery, persistence or implicit retries.
public sealed class CloseEditSession(CloseEdit edit, string key, string binding, bool restore)
{
    private int used;

    public SettingReturn Commit(FileStream file, CloseEdit durableReceipt, CancellationToken stop)
    {
        if (Interlocked.Exchange(ref used, 1) != 0 || durableReceipt != edit || !file.CanRead ||
            !file.CanWrite || !file.CanSeek || file.Length is < 1 or > SavedClose.MaxBytes)
            throw new InvalidOperationException();
        var bytes = new byte[checked((int)file.Length)];
        try
        {
            stop.ThrowIfCancellationRequested();
            file.Position = 0;
            file.ReadExactly(bytes);
            var patch = edit.Plan(bytes, key, binding, restore);
            file.Position = patch.Offset;
            if (file.Length != bytes.Length || file.ReadByte() != bytes[patch.Offset])
                throw new InvalidOperationException();
            file.Position = patch.Offset;
            stop.ThrowIfCancellationRequested();
            // From here on a failure is ambiguous. Inspect from a fresh handle before any recovery.
            file.WriteByte(patch.Value);
            file.Flush(flushToDisk: true);
            file.Position = 0;
            file.ReadExactly(bytes);
            var result = edit.Inspect(bytes, key, binding);
            if (file.Length != bytes.Length || result != (restore ? SettingReturn.Original : SettingReturn.Changed))
                throw new IOException();
            return result;
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }
}

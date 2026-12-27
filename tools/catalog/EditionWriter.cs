using System.Security.Cryptography;
using BTM.Core;

internal static class EditionWriter
{
    internal static void Publish(byte[] data, string destination, Action<string> report,
        Func<string, byte[]>? read = null, Action<Stream, byte[]>? write = null)
    {
        string output = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
        string temp = output + "." + Guid.NewGuid().ToString("N");
        read ??= File.ReadAllBytes;
        write ??= (stream, bytes) => stream.Write(bytes);
        byte[] sig, trust;
        using (var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256))
        {
            sig = signer.SignData(data, HashAlgorithmName.SHA256);
            trust = [.. SHA256.HashData(data), .. signer.ExportSubjectPublicKeyInfo()];
        }
        int count = OfflineCatalog.Verify(data, sig, trust).Profiles.Length;
        var created = new List<string>();
        Directory.CreateDirectory(temp);
        try
        {
            var files = new[] { ("edition.json", data), ("edition.sig", sig), ("edition.pin", trust) };
            foreach (var (file, bytes) in files)
            {
                string path = Path.Combine(temp, file);
                using var stream = File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                created.Add(path);
                write(stream, bytes);
                stream.Flush(flushToDisk: true);
            }
            byte[][] copies = created.Select(read).ToArray();
            for (int i = 0; i < files.Length; i++)
                if (!copies[i].AsSpan().SequenceEqual(files[i].Item2)) throw new InvalidDataException();
            OfflineCatalog.Verify(copies[0], copies[1], copies[2]);
            Directory.Move(temp, output);
        }
        catch
        {
            foreach (string file in created) File.Delete(file);
            Directory.Delete(temp);
            throw;
        }
        // The rename committed. A broken stdout cannot turn it into a rejection.
        try { report($"Verified: {count}"); }
        catch (Exception e) when (e is not OutOfMemoryException) { }
    }
}

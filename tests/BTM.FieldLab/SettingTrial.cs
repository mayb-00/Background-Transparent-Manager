using BTM.Core;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

// Synthetic profiles only. The fresh verifier takes bounded bytes, never paths or launch instructions.
internal static class SettingTrial
{
    private const string Key = "extensions.ignoreRecommendations";
    private static readonly byte[] Binding = SHA256.HashData("BTM/fixture/profile/1"u8);

    internal static int VerifyPipe()
    {
        if (!Console.IsInputRedirected || !Console.IsOutputRedirected) return 2;
        using var input = Console.OpenStandardInput();
        var data = new byte[4097];
        int count = input.ReadAtLeast(data, data.Length, false);
        if (count is <= 100 or > 4096) return 2;
        var state = RecommendationSetting.Recover(data.AsSpan(100, count - 100), Binding, data.AsSpan(0, 100), out var restored);
        if (restored != null) Console.OpenStandardOutput().Write(restored);
        return state switch { SettingReturn.Original => 0, SettingReturn.Changed => 10, _ => 11 };
    }

    private static async Task<byte[]> Independent(byte[] receipt, byte[] content, int expected)
    {
        using var verifier = Process.Start(new ProcessStartInfo(Environment.ProcessPath!)
        {
            ArgumentList = { "--verify-fixture-bytes" }, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true
        }) ?? throw new IOException();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        using var result = new MemoryStream();
        var read = verifier.StandardOutput.BaseStream.CopyToAsync(result, deadline.Token);
        using (var stream = verifier.StandardInput.BaseStream)
        {
            await stream.WriteAsync(receipt, deadline.Token);
            await stream.WriteAsync(content, deadline.Token);
        }
        await Task.WhenAll(read, verifier.WaitForExitAsync(deadline.Token));
        if (verifier.ExitCode != expected || (expected != 10 && result.Length != 0)) throw new IOException("Return state");
        return result.ToArray();
    }

    private static void Create(string file, byte[] bytes)
    {
        using (var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            stream.Write(bytes);
            stream.Flush(true);
        }
        if (!File.ReadAllBytes(file).SequenceEqual(bytes)) throw new IOException("Readback");
    }

    internal static async Task Run()
    {
        foreach (var setting in new[] { "", $"\"{Key}\":false," })
        {
            var dir = Directory.CreateTempSubdirectory("BTM-Setting-");
            string file = Path.Combine(dir.FullName, "fixture.jsonc"), ledger = Path.Combine(dir.FullName, "fixture.receipt");
            string stage = Path.Combine(dir.FullName, "fixture.stage");
            try
            {
                byte[] original = Encoding.UTF8.GetBytes("{ // control\r\n" + setting + "\"keep\":[7,true],\r\n}");
                Create(file, original);
                var plan = RecommendationSetting.Preview(File.ReadAllBytes(file), Binding);
                var (changed, receipt) = plan.Prepare(File.ReadAllBytes(file), Binding);
                Create(ledger, receipt);
                Task<byte[]> Review(int expected) => Independent(File.ReadAllBytes(ledger), File.ReadAllBytes(file), expected);
                await Review(0); // Receipt persisted, change not yet made.
                Create(stage, changed);
                using (var pinned = File.OpenRead(file))
                {
                    try { File.Replace(stage, file, null); throw new InvalidOperationException("File was not pinned"); }
                    catch (IOException) { /* Windows sharing conflict: neither replay nor discard the receipt. */ }
                }
                await Review(0);
                if (!File.ReadAllBytes(stage).SequenceEqual(changed)) throw new IOException("Stage changed");
                File.Replace(stage, file, null);
                var saved = File.ReadAllBytes(file);
                using var doc = JsonDocument.Parse(saved, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
                if (!doc.RootElement.GetProperty(Key).GetBoolean() || doc.RootElement.GetProperty("keep").GetRawText() != "[7,true]")
                    throw new InvalidDataException();
                var recovered = await Review(10);
                if (!original.SequenceEqual(recovered)) throw new IOException("Byte restoration");
                File.AppendAllText(file, " // concurrent edit");
                var external = File.ReadAllBytes(file);
                await Review(11);
                if (!File.ReadAllBytes(file).SequenceEqual(external)) throw new IOException("External edit changed");
                // Only the fixture author reverts its injected edit. Re-verify; do not reuse the old answer.
                File.WriteAllBytes(file, saved);
                Create(stage, await Review(10));
                File.Replace(stage, file, null);
                await Review(0);
                if (!File.ReadAllBytes(file).SequenceEqual(original)) throw new IOException("Final mismatch");
            }
            finally
            {
                File.Delete(stage); File.Delete(ledger); File.Delete(file); dir.Delete();
            }
        }
        Console.WriteLine("Live: synthetic JSONC profiles, pinned replacement refusal, independent receipt recovery and external edits passed");
    }
}

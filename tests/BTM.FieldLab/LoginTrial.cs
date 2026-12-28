using System.Diagnostics;
using System.Security.Cryptography;
using BTM.Core;

// A private two-signal fixture. No registry writes or execution of registration strings.
internal static class LoginTrial
{
    internal static async Task Run()
    {
        var folder = Directory.CreateTempSubdirectory("BTM-Login-");
        string ui = Path.Combine(folder.FullName, "preference"), slot = Path.Combine(folder.FullName, "inert-slot"),
            ledger = Path.Combine(folder.FullName, "original");
        var clock = Stopwatch.StartNew();
        var identity = Convert.ToHexString(SHA256.HashData("fixture/account/version"u8));
        byte[] original = "Example/fixture.exe /autorun"u8.ToArray();
        PreferenceSample Sample() => new(identity, File.Exists(slot) ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(slot))) : null,
            File.ReadAllText(ui) == "on", false, clock.ElapsedMilliseconds, true);
        void Create(string file, byte[] bytes)
        {
            using var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            stream.Write(bytes);
            stream.Flush(true);
        }
        try
        {
            File.WriteAllText(ui, "on");
            Create(slot, original);
            var before = Sample();
            Create(ledger, File.ReadAllBytes(slot));
            await Task.Delay(50);
            File.WriteAllText(ui, "off");
            if (!File.ReadAllBytes(slot).SequenceEqual(File.ReadAllBytes(ledger))) throw new InvalidDataException();
            File.Delete(slot);
            var changed = Sample();
            await Task.Delay(5150);
            var confirmed = Sample();
            if (PreferenceTrial.Review(before, changed, confirmed) != PreferenceResult.Restricted) throw new InvalidDataException();
            Create(slot, "changed"u8.ToArray());
            try { Create(slot, original); throw new InvalidOperationException(); }
            catch (IOException) when (File.ReadAllText(slot) == "changed") { }
            File.Delete(slot); // only the fixture's own conflict
            await Task.Delay(50);
            var saved = File.ReadAllBytes(ledger);
            if (!saved.SequenceEqual(original) || File.ReadAllText(ui) != "off") throw new InvalidDataException();
            Create(slot, saved);
            File.WriteAllText(ui, "on");
            var restored = Sample();
            await Task.Delay(5150);
            if (PreferenceTrial.Review(before, changed, confirmed, restored, Sample()) != PreferenceResult.Restored)
                throw new InvalidDataException();
            Console.WriteLine("Synthetic: independent preference and inert registration restored; conflict preserved");
        }
        finally
        {
            foreach (string file in new[] { ui, slot, ledger }) File.Delete(file);
            folder.Delete();
        }
    }
}

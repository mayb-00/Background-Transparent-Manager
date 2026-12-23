using System.Runtime.InteropServices;

// Standalone self-owned fixture. No BTM decisions, network, real shell icon, audio or startup settings.
internal static class Fixture
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern nint OpenDesktopW(string name, uint flags, bool inherit, uint access);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetThreadDesktop(nint desktop);

    internal static int Run()
    {
        if (!Console.IsInputRedirected || !Console.IsOutputRedirected) return 2;
        int code = 1;
        var thread = new Thread(() =>
        {
            try { code = Serve(); }
            catch (Exception e) when (e is not OutOfMemoryException) { code = 3; }
        }) { IsBackground = true };
        // STA initialization can create a hidden COM window before SetThreadDesktop.
        thread.Start();
        return thread.Join(TimeSpan.FromSeconds(45)) ? code : 4;
    }

    private static int Serve()
    {
        // Do not fall back to the interactive desktop. The private desktop lives only in this worker.
        if (!Guid.TryParseExact(Console.ReadLine(), "N", out var token)) return 2;
        var desktop = OpenDesktopW("Field" + token.ToString("N"), 0, false, 0x00cf);
        if (desktop == 0 || !SetThreadDesktop(desktop))
        {
            Console.Error.WriteLine($"Private desktop unavailable: {Marshal.GetLastWin32Error()}");
            return 5;
        }
        using var window = new Form { ShowInTaskbar = false, Width = 180, Height = 90 };
        Console.WriteLine(window.Handle.ToInt64());
        using var data = new MemoryStream();
        var buffer = new byte[1024];
        bool login = false;
        string features = "1111";
        while (Console.ReadLine() is { } command)
        {
            switch (command)
            {
                case "feature-read": Console.WriteLine(features); continue;
                case "feature-probe":
                    if (features[0] == '1') window.Show();
                    Application.DoEvents();
                    // Recommendation, extra download and install are flags only, not actual actions.
                    Console.WriteLine(features); continue;
                case string setting when setting.StartsWith("feature-set:", StringComparison.Ordinal):
                    if (setting.Split(':') is not [_, var prior, var next] || next.Length != 4 ||
                        next.Any(c => c is not ('0' or '1'))) return 8;
                    if (prior != features) { Console.WriteLine("conflict"); continue; }
                    if (prior.Zip(next).Count(x => x.First != x.Second) != 1) return 9;
                    features = next;
                    Console.WriteLine("ok"); continue;
                case "show": window.Show(); break;
                case "hide": window.Hide(); break;
                case "transfer":
                    if (data.Length >= 8192) return 6;
                    Array.Fill(buffer, (byte)(1 + data.Length / 1024));
                    data.Write(buffer); break;
                case "sync":
                    using (var copy = new MemoryStream())
                    {
                        data.Position = 0; data.CopyTo(copy);
                        if (!copy.ToArray().SequenceEqual(data.ToArray())) return 7;
                    }
                    break;
                case "media":
                    // Generate a tiny audio-like block in RAM. Never open the audio device.
                    for (int i = 0; i < buffer.Length; i++) buffer[i] = (byte)(128 + 64 * Math.Sin(i * 0.1));
                    data.SetLength(0); data.Write(buffer); break;
                case "login-on": login = true; break;
                case "login-off": login = false; break;
                case "delayed": Thread.Sleep(180); return 0;
                case "abnormal": return 23;
                case "exit": return 0;
                default: return 2;
            }
            Application.DoEvents();
            Console.WriteLine($"{data.Length}:{data.ToArray().Sum(x => (int)x)}:{(login ? 1 : 0)}");
        }
        return 0;
    }
}

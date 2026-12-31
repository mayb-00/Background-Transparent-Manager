using BTM.Core;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BTM.App;

// Private, reviewed physical layout. A card is never imported from the desktop or command line.
internal sealed record LifeCard(string Id, string Anchor, string Class, string Route,
    int Left, int Top, int Width, int Height, int TrayX, int TrayY, int ExitX, int ExitY,
    string Tray, string Exit, string HoverTray, string HoverExit)
{
    internal Rectangle Area => new(Left, Top, Width, Height);
    internal Point Target(string mode) => mode switch { "tray" => new(TrayX, TrayY), "exit" => new(ExitX, ExitY), _ => throw new InvalidDataException() };
    internal Rectangle Mask(string mode) => new(Target(mode).X - 16, Target(mode).Y - 16, 33, 33);

    internal static LifeCard? Load(OfflineProfile p)
    {
        using var stream = typeof(LifeCard).Assembly.GetManifestResourceStream("BTM.Life.close");
        if (stream == null) return null;
        if (stream.Length > 16384) throw new InvalidDataException();
        var rows = JsonSerializer.Deserialize<LifeCard[]>(stream, new JsonSerializerOptions
        {
            RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, AllowDuplicateProperties = false
        });
        if (rows is not { Length: > 0 and <= 6 }) throw new InvalidDataException();
        var a = rows.SingleOrDefault(x => x.Id == p.Id);
        if (a == null) return null;
        if (!p.Current || p.Images[0].Digest != a.Anchor || a.Class.Length is < 1 or > 96 || a.Route.Length is < 1 or > 160 ||
            a.Route.Any(char.IsControl) || a.Left is < 0 or > 4096 || a.Top is < 0 or > 4096 ||
            a.Width is < 80 or > 800 || a.Height is < 40 or > 300 || a.Tray == a.Exit ||
            !new[] { a.Exit, a.Tray, a.HoverTray, a.HoverExit }.All(x => x.Length == 64 && x.All(char.IsAsciiHexDigitUpper)) ||
            !new Rectangle(0, 0, a.Width, a.Height).Contains(a.Mask("tray")) ||
            !new Rectangle(0, 0, a.Width, a.Height).Contains(a.Mask("exit")) ||
            a.Mask("tray").IntersectsWith(a.Mask("exit"))) throw new InvalidDataException();
        return a;
    }
}

internal sealed class LifePreference(OfflineProfile profile, LifeCard card, CancellationToken stop) : IPreferencePort
{
    public string App => "life-" + profile.Id;
    public byte[]? Pending() => PreferenceStore.Load(App);
    public void Stage(byte[] receipt) => PreferenceStore.Create(App, receipt);
    public void Complete(byte[] exact) => PreferenceStore.Remove(App, exact);
    private (int Id, long Time, nint Window)? instance;
    private long started = Environment.TickCount64;

    private (string Binding, string Value) Access(string? expected = null, string? binding = null,
        string? target = null, Action? validate = null, Action? dispatched = null)
    {
        void Check()
        {
            stop.ThrowIfCancellationRequested();
            if (Environment.TickCount64 - started > 45000) throw new TimeoutException();
        }
        Check();
        var root = CatalogDrift.ObservationRoot(profile) ?? throw new InvalidDataException();
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("life-close-v1:" + CatalogKeep.Binding(profile) + root)));
        if (binding != null && binding != key) throw new InvalidDataException();
        nint h = PreferenceSurface.Foreground();
        if (h == 0 || PreferenceSurface.GetWindowThreadProcessId(h, out int pid) == 0 || PreferenceSurface.Class(h) != card.Class)
            throw new InvalidDataException();
        using var p = Process.GetProcessById(pid);
        var pin = (pid, p.StartTime.ToUniversalTime().Ticks, h);
        instance ??= pin;
        if (instance != pin || !CatalogRuntime.SameOwner(p) ||
            !Path.Combine(root, profile.Images[0].File).Equals(CatalogRuntime.Image(p), StringComparison.OrdinalIgnoreCase) ||
            ImageReview.Inspect(root, profile, 0, WindowsApi.SignedBy).State != "matched") throw new InvalidDataException();
        string ReadMode()
        {
            Check();
            string pixel = LifeInput.Hash(p, h, card.Area, null);
            return pixel == card.Tray ? "tray" : pixel == card.Exit ? "exit" : throw new InvalidDataException();
        }
        string mode = ReadMode();
        Thread.Sleep(180);
        if (mode != ReadMode()) throw new InvalidDataException();
        if (target != null)
        {
            if (mode != expected || target == mode || validate == null || dispatched == null) throw new InvalidDataException();
            LifeInput.Click(p, h, card.Area, card.Target(target), () =>
            {
                Check();
                if (LifeInput.Hash(p, h, card.Area, card.Mask(target)) != (target == "tray" ? card.HoverTray : card.HoverExit)) throw new InvalidDataException();
            }, () => { Check(); validate(); }, dispatched);
            Thread.Sleep(750);
        }
        return (key, mode);
    }
    public (string Binding, string Value) Read() => Access();
    public void Set(string binding, string expected, string target, Action validate, Action dispatched) =>
        Access(expected, binding, target, validate, dispatched);
}

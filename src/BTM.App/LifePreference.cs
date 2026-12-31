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
    string Tray, string Exit, string HoverTray, string HoverExit, bool Links = false,
    string? OnAlternate = null, string? OffAlternate = null,
    string? HoverOnAlternate = null, string? HoverOffAlternate = null, bool Rounded = false,
    LifeConfirmation? Confirm = null, bool Login = false)
{
    internal Point? RoundedCenter => Rounded ? Target(First) : null;
    internal bool Toggle => Links || Login;
    internal string Slot => Login ? "life-bilibili-login" : Links ? "life-thunder-links" : "life-" + Id;
    internal string Title => Login ? "开机启动" : Links ? "链接识别" : "关闭行为";
    internal string First => Toggle ? "on" : "tray";
    internal string Second => Toggle ? "off" : "exit";
    internal Rectangle Area => new(Left, Top, Width, Height);
    internal Point Target(string mode) => mode == First ? new(TrayX, TrayY) :
        mode == Second ? new(ExitX, ExitY) : throw new InvalidDataException();
    internal Rectangle Mask(string mode) => new(Target(mode).X - 16, Target(mode).Y - 16, 33, 33);

    internal static LifeCard? Load(OfflineProfile p, bool login = false)
    {
        using var stream = typeof(LifeCard).Assembly.GetManifestResourceStream("BTM.Life.close");
        if (stream == null) return null;
        if (stream.Length > 16384) throw new InvalidDataException();
        var rows = JsonSerializer.Deserialize<LifeCard[]>(stream, new JsonSerializerOptions
        {
            RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, AllowDuplicateProperties = false
        });
        if (rows is not { Length: > 0 and <= 7 }) throw new InvalidDataException();
        var a = rows.SingleOrDefault(x => x.Id == p.Id && x.Login == login);
        if (a == null) return null;
        if (!p.Current || p.Images[0].Digest != a.Anchor || a.Class.Length is < 1 or > 96 || a.Route.Length is < 1 or > 160 ||
            a.Route.Any(char.IsControl) || a.Left is < 0 or > 4096 || a.Top is < 0 or > 4096 ||
            a.Width is < 80 or > 800 || a.Height is < 40 or > 300 || a.Tray == a.Exit ||
            !new[] { a.Exit, a.Tray, a.HoverTray, a.HoverExit }.All(x => x.Length == 64 && x.All(char.IsAsciiHexDigitUpper)) ||
            !new Rectangle(0, 0, a.Width, a.Height).Contains(a.Mask(a.First)) ||
            !new Rectangle(0, 0, a.Width, a.Height).Contains(a.Mask(a.Second))) throw new InvalidDataException();
        if ((a.Id == "iqiyi") != (a.Confirm != null)) throw new InvalidDataException();
        if (a.Confirm != null)
        {
            if (a.Links || a.HoverTray == a.HoverExit) throw new InvalidDataException();
            _ = a.Confirm.Index(p);
        }
        var alternatives = new[] { a.OnAlternate, a.OffAlternate, a.HoverOnAlternate, a.HoverOffAlternate };
        if (a.Rounded && (!a.Links || alternatives.Any(x => x != null))) throw new InvalidDataException();
        if (alternatives.Any(x => x != null && (!a.Links || x.Length != 64 || !x.All(char.IsAsciiHexDigitUpper))))
            throw new InvalidDataException();
        if (a.Login && (a.Links || a.Id != "bilibili" || a.Confirm != null)) throw new InvalidDataException();
        if (a.Toggle)
        {
            string?[] enabled = [a.Tray, a.OnAlternate, a.HoverExit, a.HoverOnAlternate];
            string?[] disabled = [a.Exit, a.OffAlternate, a.HoverTray, a.HoverOffAlternate];
            if ((a.Links && a.Id != "thunder") || a.Target(a.First) != a.Target(a.Second) || enabled.Intersect(disabled).Any(x => x != null))
                throw new InvalidDataException();
        }
        else if (a.Mask(a.First).IntersectsWith(a.Mask(a.Second))) throw new InvalidDataException();
        return a;
    }
}

internal sealed class LifePreference(OfflineProfile profile, LifeCard card, CancellationToken stop) : IPreferencePort
{
    public string App => card.Slot;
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
            if (Environment.TickCount64 - started > (card.Confirm == null ? 45000 : 95000)) throw new TimeoutException();
        }
        Check();
        var root = CatalogDrift.ObservationRoot(profile) ?? throw new InvalidDataException();
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes((card.Login ? "life-login-v1:" : card.Links ? "life-links-v1:" : "life-close-v1:") + CatalogKeep.Binding(profile) + root)));
        if (binding != null && binding != key) throw new InvalidDataException();
        nint h = PreferenceSurface.Foreground();
        if (h == 0 || PreferenceSurface.GetWindowThreadProcessId(h, out int pid) == 0 || PreferenceSurface.Class(h) != card.Class)
            throw new InvalidDataException();
        using var p = Process.GetProcessById(pid);
        var pin = (pid, p.StartTime.ToUniversalTime().Ticks, h);
        instance ??= pin;
        int index = card.Confirm?.Index(profile) ?? 0;
        if (instance != pin || !CatalogRuntime.SameOwner(p) ||
            !Path.Combine(root, profile.Images[index].File).Equals(CatalogRuntime.Image(p), StringComparison.OrdinalIgnoreCase) ||
            (index != 0 && ImageReview.Inspect(root, profile, index, WindowsApi.SignedBy).State != "matched") ||
            ImageReview.Inspect(root, profile, 0, WindowsApi.SignedBy).State != "matched") throw new InvalidDataException();
        string ReadMode()
        {
            Check();
            card.Confirm?.Check(p, h, true);
            string pixel = LifeInput.Hash(p, h, card.Area, null, card.RoundedCenter);
            if (pixel == card.Tray || pixel == card.OnAlternate) return card.First;
            if (pixel == card.Exit || pixel == card.OffAlternate) return card.Second;
            throw new InvalidDataException();
        }
        string mode = ReadMode();
        Thread.Sleep(180);
        if (mode != ReadMode()) throw new InvalidDataException();
        void VerifyLogin()
        {
            if (card.Login) LifeRunCheck.Verify(Path.Combine(root, profile.Images[0].File), mode == "on");
        }
        VerifyLogin();
        if (target != null)
        {
            if (mode != expected || target == mode || validate == null || dispatched == null) throw new InvalidDataException();
            LifeInput.Click(p, h, card.Area, card.Target(target), () =>
            {
                Check();
                // Never obscure the check mark when checking a toggle.
                card.Confirm?.Check(p, h, true);
                string hovered = LifeInput.Hash(p, h, card.Area, card.Toggle || card.Confirm != null ? null : card.Mask(target), card.RoundedCenter);
                bool enabling = target == card.First;
                if (hovered != (enabling ? card.HoverTray : card.HoverExit) &&
                    hovered != (enabling ? card.HoverOffAlternate : card.HoverOnAlternate)) throw new InvalidDataException();
            }, () => { Check(); validate(); VerifyLogin(); }, dispatched, animatedToggle: card.Login);
            Thread.Sleep(750);
            if (card.Confirm is { } dialog)
            {
                var next = dialog.WaitForReview(p, h, card, target, Check);
                instance = (pid, pin.Item2, next);
            }
        }
        return (key, mode);
    }
    public (string Binding, string Value) Read() => Access();
    public void Set(string binding, string expected, string target, Action validate, Action dispatched) =>
        Access(expected, binding, target, validate, dispatched);
}

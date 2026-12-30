using BTM.Core;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Automation;

namespace BTM.App;

internal static partial class CatalogRuntime
{
    internal static (string Binding, string Value) DouyinSetting(string? binding, string? before, string? target, CancellationToken stop, ref (int Id, long Time)? instance, Action? validate = null, Action? dispatched = null)
    {
        var profile = ExitRound.Profile();
        var row = Inspect(profile);
        if (!row.Verified || row.Root == null || row.ExternalNames != 0) throw new InvalidDataException("未核实抖音安装或实例。");
        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("close-v1:" + CatalogKeep.Binding(profile) + row.Root)));
        if (binding != null && binding != key) throw new InvalidDataException();
        nint h = PreferenceSurface.Foreground();
        if (GetWindowThreadProcessId(h, out int pid) == 0) throw new InvalidDataException();
        var entry = profile.Images[0];
        var pin = row.Pins.Single(x => x.Id == pid && x.File == entry.File);
        using var p = Process.GetProcessById(pid);
        if (!Owner(p) || p.StartTime.ToUniversalTime().Ticks != pin.Created ||
            !Path.Combine(row.Root, entry.File).Equals(p.MainModule?.FileName, Eq)) throw new InvalidDataException();
        instance ??= (pid, pin.Created);
        if (instance != (pid, pin.Created)) throw new InvalidDataException();
        var surface = new PreferenceSurface(p, stop);
        return (key, surface.Access(h, before, target, validate, dispatched));
    }

    internal static bool SameOwner(Process p) => Owner(p);
}

internal sealed class PreferenceSurface(Process process, CancellationToken stop)
{
    [DllImport("user32", EntryPoint = "GetForegroundWindow")] internal static extern nint Foreground();
    [DllImport("user32")] internal static extern uint GetWindowThreadProcessId(nint h, out int pid);
    [DllImport("user32")] internal static extern bool IsIconic(nint h);
    [DllImport("user32")] internal static extern bool IsWindowVisible(nint h);
    [DllImport("user32")] private static extern bool IsWindowEnabled(nint h);
    [DllImport("user32")] private static extern uint GetDpiForWindow(nint h);
    [DllImport("user32")] private static extern nint WindowFromPoint(Point pt);
    [DllImport("user32")] private static extern nint GetAncestor(nint h, uint flag);
    [DllImport("user32")] private static extern short GetAsyncKeyState(int key);
    [StructLayout(LayoutKind.Sequential)]
    private struct Mouse { public int X, Y; public uint Data, Flags, Time; public nuint Info; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Input { public uint Type; public Mouse Mouse; }
    [DllImport("user32")] private static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(nint h, StringBuilder name, int size);
    internal static string Class(nint h)
    {
        var name = new StringBuilder(128);
        return GetClassNameW(h, name, name.Capacity) > 0 ? name.ToString() : "";
    }

    private readonly long start = Environment.TickCount64;
    private void Guard(nint h)
    {
        stop.ThrowIfCancellationRequested();
        if (Environment.TickCount64 - start >= 25000 || process.HasExited || h == 0 || Foreground() != h ||
            GetWindowThreadProcessId(h, out int pid) == 0 || pid != process.Id || !IsWindowVisible(h) || IsIconic(h) ||
            !IsWindowEnabled(h) || Class(h) != "Chrome_WidgetWin_1" || GetDpiForWindow(h) != 144) throw new InvalidDataException();
    }

    private void PointAt(nint h, Point pt, bool click, Action? verify = null, Action? validate = null, Action? dispatched = null)
    {
        void Check()
        {
            Guard(h);
            if (GetAncestor(WindowFromPoint(pt), 2) != h || new[] { 1, 2, 4, 16, 17, 18, 91, 92 }.Any(k => GetAsyncKeyState(k) < 0))
                throw new InvalidDataException();
        }
        Check();
        Cursor.Position = pt;
        Thread.Sleep(160);
        verify?.Invoke();
        Check();
        if (Cursor.Position != pt) throw new InvalidDataException();
        if (click)
        {
            validate?.Invoke();
            Check();
            if (Cursor.Position != pt) throw new InvalidDataException();
            Input down = new() { Mouse = new() { Flags = 2 } }, up = new() { Mouse = new() { Flags = 4 } };
            int size = Marshal.SizeOf<Input>();
            uint sent = SendInput(2, [down, up], size);
            if (sent == 1) SendInput(1, [up], size);
            if (sent == 0) throw new InvalidDataException();
            dispatched?.Invoke();
            if (sent != 2) throw new InvalidDataException();
        }
        Thread.Sleep(850);
    }

    private static Point Label(nint h, string label)
    {
        var nodes = AutomationElement.FromHandle(h).FindAll(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.NameProperty, label));
        var node = nodes.Cast<AutomationElement>().Single(n => !n.Current.IsOffscreen);
        var r = node.Current.BoundingRectangle;
        if (r.IsEmpty || r.Width < 10 || r.Height < 10) throw new InvalidDataException();
        return new((int)(r.Left + r.Width / 2), (int)(r.Top + r.Height / 2));
    }

    private void Navigate(nint h)
    {
        var root = AutomationElement.FromHandle(h);
        var bounds = root.Current.BoundingRectangle;
        if (bounds.Width < 1300 || bounds.Height < 800 || root.FindFirst(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.NameProperty, "最小化到托盘")) != null) return;
        Point corner = new((int)bounds.Left + 18, (int)bounds.Bottom - 78);
        using var bitmap = new Bitmap(82, 63);
        using (var graphics = Graphics.FromImage(bitmap)) graphics.CopyFromScreen(corner, Point.Empty, bitmap.Size);
        bool match = false;
        foreach (string name in new[] { "BTM.Gear.normal", "BTM.Gear.alternate" })
        {
            using var stream = typeof(PreferenceSurface).Assembly.GetManifestResourceStream(name);
            if (stream == null) continue;
            using var sample = new Bitmap(stream);
            if (sample.Size == bitmap.Size && Enumerable.Range(0, bitmap.Height).All(y => Enumerable.Range(0, bitmap.Width)
                .All(x => sample.GetPixel(x, y) == bitmap.GetPixel(x, y)))) { match = true; break; }
        }
        if (!match) throw new InvalidDataException("未匹配菜单图标，请先打开抖音基本设置。");
        PointAt(h, new(corner.X + 42, corner.Y + 35), true, () =>
        {
            if (root.Current.BoundingRectangle != bounds) throw new InvalidDataException();
        });
        PointAt(h, Label(h, "通用设置"), false);
        Point basic = Label(h, "基本设置");
        PointAt(h, basic, true, () => { if (Label(h, "基本设置") != basic) throw new InvalidDataException(); });
    }

    internal string Access(nint h, string? before, string? target, Action? validate, Action? dispatched)
    {
        Guard(h);
        Navigate(h);
        h = Foreground();
        Guard(h);
        var sample = CloseDots.Read(h, process.Id);
        Thread.Sleep(200);
        if (CloseDots.Read(h, process.Id) != sample) throw new InvalidDataException();
        Guard(h);
        if (target == null) return sample.Value;
        if (before != sample.Value || target == before || target is not ("tray" or "exit")) throw new InvalidDataException();
        var origin = Cursor.Position;
        var point = target == "tray" ? sample.Tray : sample.Exit;
        try
        {
            PointAt(h, point, true, () => CloseDots.CheckHover(h, process.Id, sample.Tray, sample.Exit),
                validate ?? throw new InvalidOperationException(), dispatched ?? throw new InvalidOperationException());
        }
        finally
        {
            if (Foreground() == h && Cursor.Position == point) Cursor.Position = origin;
        }
        Thread.Sleep(400);
        Guard(h);
        if (CloseDots.Read(h, process.Id).Value != target) throw new InvalidDataException();
        return target;
    }
}

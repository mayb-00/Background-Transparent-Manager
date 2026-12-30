using BTM.Core;
using System.Diagnostics;
using static BTM.App.PreferenceSurface;

namespace BTM.App;

internal sealed class PreferencePort(string app, Action<string> report, CancellationToken token) : IPreferencePort
{
    public string App { get; } = app is "ldplayer" or "douyin" ? app : throw new ArgumentException(nameof(app));
    private (int Id, long Time)? instance;
    internal bool Recovering { get; private set; }
    internal void Recover()
    {
        Recovering = true;
        // Do not migrate a running experiment to a replacement instance.
    }
    private CancellationToken Stop => Recovering ? CancellationToken.None : token;
    private readonly long opened = Environment.TickCount64;
    public byte[]? Pending() => PreferenceStore.Load(App);
    public void Stage(byte[] receipt) => PreferenceStore.Create(App, receipt);
    public void Complete(byte[] exact) => PreferenceStore.Remove(App, exact);
    public (string Binding, string Value) Read()
    {
        if (App == "ldplayer") return NativePreference.ReadLd();
        WaitForWindow();
        return CatalogRuntime.DouyinSetting(null, null, null, Stop, ref instance);
    }
    public void Set(string binding, string expected, string target, Action validate, Action dispatched)
    {
        Stop.ThrowIfCancellationRequested();
        if (!Recovering && Environment.TickCount64 - opened >= 60000) throw new TimeoutException();
        if (App == "ldplayer") NativePreference.SetLd(binding, expected, target, () => { validate(); dispatched(); });
        else CatalogRuntime.DouyinSetting(binding, expected, target, Stop, ref instance, validate, dispatched);
    }

    private nint WaitForWindow()
    {
        long start = Environment.TickCount64;
        do
        {
            Stop.ThrowIfCancellationRequested();
            nint h = Foreground();
            if (Class(h) == (App == "ldplayer" ? "LDPlayerMainFrame" : "Chrome_WidgetWin_1") &&
                GetWindowThreadProcessId(h, out int pid) != 0 && IsWindowVisible(h) && !IsIconic(h))
            {
                using var p = Process.GetProcessById(pid);
                if (p.ProcessName.Equals(App == "ldplayer" ? "dnplayer" : "douyin", StringComparison.OrdinalIgnoreCase)) return h;
            }
            Thread.Sleep(200);
        } while (Environment.TickCount64 - start < 45000);
        throw new TimeoutException();
    }

    private static bool AutomationMain(nint h) => System.Windows.Automation.AutomationElement.FromHandle(h).Current.BoundingRectangle.Width >= 1300;

    internal string Observe(PreferencePreview expected)
    {
        bool ld = App == "ldplayer";
        report(ld ? "请打开雷电默认实例，等提示后再点 ×。" : "请关闭设置页并切回抖音主窗口，等提示后再点 ×。");
        nint h;
        long until = Environment.TickCount64 + 45000;
        do
        {
            h = WaitForWindow();
            if (ld || AutomationMain(h)) break;
            Thread.Sleep(250);
        } while (Environment.TickCount64 < until);
        if (!ld && !AutomationMain(h)) throw new InvalidDataException();
        if (GetWindowThreadProcessId(h, out int id) == 0) throw new InvalidDataException();
        using var p = Process.GetProcessById(id);
        _ = p.SafeHandle;
        if (!CatalogRuntime.SameOwner(p)) throw new InvalidDataException();
        if (ld) NativePreference.CheckLdEffect(p, expected.Current);
        else
        {
            var profile = CatalogRuntime.ExitRound.Profile();
            var row = CatalogRuntime.Inspect(profile);
            if (instance != (id, p.StartTime.ToUniversalTime().Ticks) || !row.Current || row.ExternalNames != 0 || row.Root == null || row.Pins.Count(x => x.Id == id &&
                x.Created == p.StartTime.ToUniversalTime().Ticks && x.File == profile.Images[0].File && x.Window == h) != 1)
                throw new InvalidDataException();
        }
        if (p.HasExited || Foreground() != h || IsIconic(h) || !IsWindowVisible(h)) throw new InvalidDataException();
        report("已锁定原实例。请现在点主窗口 ×；出现确认框时先停留两秒。");
        long start = Environment.TickCount64;
        bool prompt = false;
        while (Environment.TickCount64 - start < 60000)
        {
            Stop.ThrowIfCancellationRequested();
            if (p.WaitForExit(100))
            {
                if (p.ExitCode != 0 || expected.Current != "exit" || prompt) throw new InvalidDataException();
                report("观察结果：原主程序正常退出，未采到确认框。");
                return "normal-exit";
            }
            var front = Foreground();
            if (ld && Class(front) == "LDPlayerMsgFrame" && GetWindowThreadProcessId(front, out int owner) != 0 && owner == id)
            {
                if (!prompt) report("观察到雷电消息框，请确认是否为退出提示，取消后返回主窗口。");
                prompt = true;
            }
            if (ld && prompt && expected.Current == "confirm" && front == h && !p.HasExited)
            {
                report("观察结果：出现消息框后原实例仍在；消息内容需人工核对。");
                return "dialog-returned";
            }
            if (!ld && expected.Current == "tray" && IsIconic(h) && GetWindowThreadProcessId(h, out int again) != 0 && again == id)
            {
                if (p.WaitForExit(3000) || !IsIconic(h) || GetWindowThreadProcessId(h, out int same) == 0 || same != id) throw new InvalidDataException();
                report("原主程序仍在，窗口已最小化。请唤回同一实例，保持前台两秒。");
                while (Environment.TickCount64 - start < 60000)
                {
                    Stop.ThrowIfCancellationRequested();
                    if (p.WaitForExit(150)) throw new InvalidDataException();
                    if (Foreground() == h && !IsIconic(h) && IsWindowVisible(h))
                    {
                        report("观察结果：已唤回原主窗口；仅凭现象不能区分最小化按钮与 ×。");
                        return "minimized-returned";
                    }
                }
                throw new TimeoutException();
            }
        }
        throw new TimeoutException();
    }
}

internal static partial class NativePreference
{
    internal static void CheckLdEffect(Process p, string value)
    {
        var card = LdCard;
        if (!Path.Combine(card.Root, card.Image).Equals(p.MainModule?.FileName, StringComparison.OrdinalIgnoreCase) ||
            LdValue(Read(card)) != value) throw new InvalidDataException();
    }
}

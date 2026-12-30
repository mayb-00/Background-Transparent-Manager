using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using BTM.Core;

namespace BTM.App;

internal static partial class CatalogRuntime
{
    // A private, verified catalog and one new launch. No incoming PID, path, raw command or CLI grant.
    internal sealed partial class ExitRound
    {
        private readonly OfflineProfile profile;
        private readonly ExitChoice choice;
        private readonly Func<ExitChoice> read;
        private readonly Action<string> report;
        private readonly KeepMark keep;
        private readonly CancellationToken stop;
        private readonly Dictionary<int, Process> held = [];
        internal static readonly Lock NativeDispatch = new();
        private readonly Lock gate = new();
        private bool ended, ready, requested;
        private long requestedAt;
        private nint requestingPanel;
        private int dispatched, confirmed;
        private bool posted;
        [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
        private int started;
        private string root = "";
        private ExitSentinel? sentinel;

        private static Mutex ActionLease()
        {
            var lease = new Mutex(false, CatalogKeep.Lease, out bool first);
            if (first) return lease;
            lease.Dispose();
            throw new InvalidOperationException("其他适配操作正在进行");
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int GetClassNameW(nint window, StringBuilder name, int size);

        internal static OfflineProfile Profile()
        {
            using var user = WindowsIdentity.GetCurrent();
            if (new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator)) throw new InvalidOperationException();
            var p = Load().Profiles.Single(p => p.Id == "douyin");
            if (!RehearsalProfile(p) || !p.Current || p.Version != "8.8.1" || p.ManualClose || p.TrackLauncher ||
                p.Tree != null || p.Pair != null || p.Service != null || p.Images.Any(i => i.Signer != p.Images[0].Signer))
                throw new InvalidDataException();
            return p;
        }

        internal ExitRound(ExitChoice choice, Func<ExitChoice> read, Action<string> report, CancellationToken stop)
            : this(choice, read, report, stop, false) { }

        private ExitRound(ExitChoice choice, Func<ExitChoice> read, Action<string> report, CancellationToken stop, bool native)
        {
            profile = Profile();
            this.native = native;
            if (choice.Binding != (native ? NativeBinding(profile) : CatalogKeep.Binding(profile)) || !choice.Continues(read())) throw new InvalidOperationException();
            this.choice = choice; this.read = read; this.report = report; this.stop = stop;
            keep = CatalogKeep.Read(profile);
        }

        internal bool CanRequest { get { lock (gate) return ready && !requested && !ended; } }
        internal string Receipt => $"中断时：关窗入队 {(posted ? "是" : "否")}，收尾调用 {dispatched} 项，确认退出 {confirmed} 项，最终状态未核实。";
        internal bool RequestExit() => RequestFrom(0);

        internal bool RequestFrom(nint panel)
        {
            lock (gate)
            {
                if (ended || requested || !ready) return false;
                if (panel != 0 && (panel != GetForegroundWindow() || WindowOwner(panel, out _) != Environment.ProcessId)) return false;
                requestingPanel = panel;
                requestedAt = Environment.TickCount64;
                return requested = true;
            }
        }

        internal void Cancel() { lock (gate) ended = true; }

        private void Check()
        {
            stop.ThrowIfCancellationRequested();
            lock (gate) if (ended) throw new OperationCanceledException();
            sentinel?.Check();
            if (!choice.Continues(read()) || !CatalogKeep.Read(profile).StillUnblocked(keep))
                throw new InvalidOperationException("策略或保护已变化");
        }

        private DeskRow Scan()
        {
            Check();
            var row = Inspect(profile);
            Check();
            if (!row.Current || row.Root == null || row.ExternalNames != 0 || root != "" && row.Root != root)
                throw new InvalidDataException("实例或安装身份不明");
            root = row.Root;
            if (native)
            {
                var tray = profile.Images[1];
                foreach (var pin in row.Pins.Where(p => p.File == tray.File))
                {
                    Hold(pin);
                    var actual = Pin(held[pin.Id], Path.Combine(root, tray.File), tray, true);
                    if ((actual with { Parent = 0 }) != pin) throw new InvalidDataException();
                    row.Pins[Array.IndexOf(row.Pins, pin)] = actual;
                }
            }
            return row with { Protection = keep };
        }

        private void Hold(DeskPin pin)
        {
            if (held.TryGetValue(pin.Id, out var prior))
            {
                if (prior.HasExited || prior.StartTime.ToUniversalTime().Ticks != pin.Created) throw new InvalidDataException();
                return;
            }
            var process = Process.GetProcessById(pin.Id);
            held.Add(pin.Id, process);
            _ = process.SafeHandle;
            if (process.HasExited || process.StartTime.ToUniversalTime().Ticks != pin.Created) throw new InvalidDataException();
        }

        private bool MainWindow(Process main, DeskPin pin)
        {
            var window = (nint)pin.Window;
            var name = new StringBuilder(256);
            return pin.Id == main.Id && pin.Window != 0 && Pin(main, Path.Combine(root, pin.File), profile.Images[0]) == pin &&
                GetClassNameW(window, name, name.Capacity) > 0 && name.ToString() == "Chrome_WidgetWin_1" &&
                IsWindowEnabled(window) && HasOnlyExpectedWindows(pin.Id, window) &&
                DeskApproval.SameWindowOwner(pin, WindowOwner(window, out uint thread), thread);
        }

        private static int WindowOwner(nint window, out uint thread)
        {
            thread = GetWindowThreadProcessId(window, out int owner);
            return owner;
        }

        internal async Task<string> Run()
        {
            if (Interlocked.Exchange(ref started, 1) != 0) throw new InvalidOperationException();
            using var lease = new Mutex(false, @"Global\BTM.ExitRound", out bool exclusive);
            if (!exclusive) return "已有其他适配操作，本轮不启动。";
            try
            {
                var images = profile.Images;
                if (Scan().Pins.Length != 0) return "已有先存组件，未启动、不接管。";
                foreach (var image in images) Verify(root, image);
                var path = Path.Combine(root, images[0].File);
                Process main;
                long boundary;
                using (var action = ActionLease())
                using (var file = File.OpenRead(path))
                {
                    if (Scan().Pins.Length != 0) return "启动前出现新组件，已取消。";
                    lock (gate)
                    {
                        Check();
                        boundary = DateTime.UtcNow.Ticks;
                        main = Process.Start(new ProcessStartInfo(path) { WorkingDirectory = root, UseShellExecute = false })
                            ?? throw new InvalidOperationException();
                        held.Add(main.Id, main);
                    }
                }
                _ = main.SafeHandle;
                report("已启动，正在核验新实例。");
                await Task.Delay(8000, stop);
                var first = Scan();
                sentinel = new ExitSentinel(root, profile, first.Pins);
                foreach (var pin in first.Pins) Hold(pin);
                await Task.Delay(1000, stop);
                var second = Scan();
                var group = new ExitGroup([], first.Pins, second.Pins, images[0].File, images[1].File,
                    images[2].File, images[3].File, boundary);
                if (!MainWindow(main, group.Main) || held.Values.Any(p => p.HasExited)) return "启动窗口或实例变化，已保留。";
                lock (gate) ready = true;
                report($"已核验 {first.Pins.Length} 个实例。请在见微选择退出抖音。");
                var wait = Stopwatch.StartNew();
                while (true)
                {
                    Check();
                    if (main.HasExited) return "未收到本轮退出请求，不接管自行消失的实例。";
                    if (wait.Elapsed >= TimeSpan.FromHours(2)) return "本轮已到期。";
                    lock (gate) if (requested) break;
                    await Task.Delay(500, stop);
                }
                foreach (var image in images) Verify(root, image);
                var current = Scan();
                if (!first.Pins.ToHashSet().SetEquals(current.Pins) || held.Values.Any(p => p.HasExited))
                    return "使用期间实例变化，不发送关窗请求。";
                using (var action = ActionLease())
                lock (gate)
                {
                    Check();
                    if (Environment.TickCount64 - requestedAt >= 5000 || !MainWindow(main, group.Main))
                        return "原窗口或请求时限不符，未发送。";
                    Check();
                    var expected = requestingPanel == 0 ? (nint)group.Main.Window : requestingPanel;
                    if (GetForegroundWindow() != expected || Environment.TickCount64 - requestedAt >= 5000)
                        return "前台或请求有效期已变化，未发送。";
                    posted = PostMessage((nint)group.Main.Window, 0x0010, 0, 0);
                    if (!posted) return "关窗请求未入队。";
                }
                report("关窗请求已入队，等待原应用处理。");
                var clock = Stopwatch.StartNew();
                var prior = first.Pins;
                // During teardown a subordinate can exit while its module is queried. Keep
                // the held handles and sticky arrival watch; do not reopen dying processes.
                while (!main.HasExited)
                {
                    await Task.Delay(300, stop);
                    Check();
                    if (clock.ElapsedMilliseconds >= 18000) return "原主进程未在时限内退出，可能已取消或转入托盘。未处理残留。";
                }
                if (main.ExitCode != 0) return "原进程异常返回，未处理。";
                report("原主进程已退出，退出码 0。正在复查残留。");
                // Wait on the actual subordinate handles instead of reopening their
                // modules mid-teardown. A failed identity scan still ends this round.
                var auxiliaries = prior.Where(p => p.File != images[2].File && p.File != images[3].File)
                    .Select(p => held[p.Id]).ToArray();
                while (auxiliaries.Any(p => !p.HasExited))
                {
                    Check();
                    if (clock.ElapsedMilliseconds >= 21000) return "仍有主程序或托盘组件，已保留。";
                    await Task.Delay(200, stop);
                }
                long last = clock.ElapsedMilliseconds;
                await Task.Delay(1200, stop);
                Check();
                DeskPin[]? stable = null;
                long since = 0;
                while (clock.ElapsedMilliseconds < 29000)
                {
                    long before = clock.ElapsedMilliseconds;
                    var pins = Scan().Pins;
                    long after = clock.ElapsedMilliseconds;
                    if (after - last > 3000 || pins.Any(p => !prior.Contains(p))) return "出现新成员、重开或采样缺口，已停止。";
                    last = before; prior = pins;
                    if (stable == null || !stable.ToHashSet().SetEquals(pins)) { stable = pins; since = after; }
                    else if (before - since >= 5000)
                    {
                        var targets = group.Review(group.Main, main.ExitCode, after, stable, pins, before - since, false);
                        if (held.Values.Any(p => !targets.Any(t => t.Id == p.Id) && !p.HasExited)) throw new InvalidDataException();
                        return await Settle(targets.OrderBy(p => p.File == profile.Residual).ToArray());
                    }
                    await Task.Delay(600, stop);
                }
                return "未能确认稳定残留。";
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                if (e is InvalidOperationException && e.Message is "出现同名新实例或更新进程。" or "采样间隔过长。" or
                    "程序文件发生变化。" or "保护状态发生变化。" or "策略或保护已变化" or "进程采样异常。" or "目录监测失败。")
                    report(e.Message);
                report(Receipt);
                throw;
            }
            finally { Cancel(); sentinel?.Dispose(); foreach (var p in held.Values) p.Dispose(); }
        }

        private async Task<string> Settle(DeskPin[] reviewed, ExitGroup? group = null)
        {
            report($"稳定残留 {reviewed.Length} 项，正在逐项核实。");
            long start = Environment.TickCount64;
            var review = group == null ? new ExitSettlement(choice, reviewed, start) : new ExitSettlement(choice, reviewed, start, group);
            foreach (var pin in reviewed)
            {
                if (pin.Window != 0 && !Widget(pin) || !SameWindows(pin)) return "窗口角色未核实，已保留。";
                var target = held[pin.Id];
                var io = ProcessIo.Read(target.SafeHandle) ?? throw new InvalidDataException();
                foreach (var stamp in profile.Images) Verify(root, stamp);
                var image = profile.Images.Single(i => i.File == pin.File);
                var path = Path.Combine(root, pin.File);
                using var file = File.OpenRead(path);
                Verify(root, image);
                if (StudyLibrary.Load(true).Any(pair => pair.Rule.Components.Any(c =>
                    Path.GetFileName(c.File).Equals(Path.GetFileName(path), Eq)))) return "可能与其他规则共享，已保留。";
                async Task Independent()
                {
                    using var snapshot = Process.GetProcessById(pin.Id);
                    await Task.Run(() => CheckIndependent(snapshot), stop).WaitAsync(TimeSpan.FromSeconds(3), stop);
                }
                await Independent();
                AudioActivity.RequireNoActiveAudio(Scan());
                await Task.Delay(1100, stop);
                await Independent();
                long before = Environment.TickCount64;
                var now = Scan();
                if (review.Next(read(), now.Pins, Environment.TickCount64) != pin) throw new InvalidDataException();
                using (var action = ActionLease())
                lock (gate)
                {
                    Check();
                    if (ProcessIo.Read(target.SafeHandle) != io) return "组件仍有读写，保留。";
                    if (Pin(target, path, image, true) != pin || !SameWindows(pin) ||
                        Environment.TickCount64 - before >= 1500 || Environment.TickCount64 - start >= 15000)
                        return "最终身份、窗口或时限不符，已停止。";
                    if (native) sentinel!.CheckNow();
                    Check();
                    if (native && (StudyDiscovery.ExitConflict(held.Keys, now.Pins, profile, stop) ||
                        Environment.TickCount64 - before >= 1500 || Environment.TickCount64 - start >= 15000))
                        throw new InvalidOperationException("检测到组件变化或核验超时。");
                    // Never serialize UI cancellation behind enumeration or registry I/O.
                    lock (NativeDispatch)
                    {
                        stop.ThrowIfCancellationRequested();
                        dispatched++;
                        target.Kill(false);
                    }
                }
                report("系统已接受单项请求，正在等待原实例退出。");
                await target.WaitForExitAsync(stop).WaitAsync(TimeSpan.FromSeconds(4), stop);
                review.Confirm(pin, target.HasExited);
                confirmed++;
                report(Widget(pin) ? "已核实原组件退出：桌面挂件。" : "已核实原组件退出。");
            }
            var final = Scan();
            if (review.Next(read(), final.Pins, Environment.TickCount64) != null) throw new InvalidDataException();
            sentinel?.Dispose(); sentinel = null;
            var watch = Stopwatch.StartNew();
            var follow = new ExitReadback(reviewed);
            while (true)
            {
                long before = watch.ElapsedMilliseconds;
                var sample = Scan().Pins;
                var result = follow.Observe(before, watch.ElapsedMilliseconds, sample);
                if (result != ExitResult.Waiting)
                    return result switch
                    {
                        ExitResult.Empty when reviewed.Length == 0 => "自然退出，复查为空。未执行清理。",
                        ExitResult.Empty => $"已处理 {reviewed.Length} 项，十秒复查为空。",
                        ExitResult.Reappeared => "同类组件再次出现，未追杀新实例。",
                        _ => "复查未通过或已重开，未处理新实例。"
                    };
                await Task.Delay(650, stop);
            }
        }
    }
}

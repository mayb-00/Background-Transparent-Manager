using BTM.Core;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace BTM.App;

internal static partial class CatalogRuntime
{
    internal sealed partial class ExitRound
    {
        private readonly bool native;
        internal static string NativeBinding(OfflineProfile p) => Convert.ToHexString(
            SHA256.HashData(Encoding.ASCII.GetBytes("native-exit-widget-v2:" + CatalogKeep.Binding(p))));

        internal static async Task Watch(ExitChoice choice, Func<ExitChoice> read, Action<string> report, CancellationToken stop)
        {
            using var lease = new Mutex(false, @"Global\BTM.ExitRound", out bool first);
            if (!first) throw new InvalidOperationException("已有其他退出实验。");
            string? previous = null;
            void State(string text) { if (previous != text) report(text); previous = text; }
            while (true)
            {
                stop.ThrowIfCancellationRequested();
                if (!choice.Continues(read())) return;
                if (!Running("douyin")) State("等待抖音主程序。不会接管孤立残留。");
                else
                {
                    var round = new ExitRound(choice, read, State, stop, true);
                    try { State(await round.Follow()); }
                    catch (Exception e) when (e is not OutOfMemoryException and not OperationCanceledException)
                    {
                        if (round.dispatched != 0) State(round.Receipt);
                        State("组件变化、更新或核验不完整。本次不再处置，等待可识别的主窗口。");
                    }
                    finally
                    {
                        round.Cancel(); round.sentinel?.Dispose();
                        foreach (var p in round.held.Values) p.Dispose();
                    }
                }
                await Task.Delay(1500, stop);
            }
        }

        private static bool Running(string name)
        {
            var instances = Process.GetProcessesByName(name);
            foreach (var p in instances) p.Dispose();
            return instances.Length != 0;
        }

        private async Task<string> Follow()
        {
            var images = profile.Images;
            var first = Scan();
            if (!first.Pins.Any(p => p.File == images[0].File && p.Window != 0))
                return "未见可核验的主窗口，继续等待。";
            foreach (var image in images) Verify(root, image);
            foreach (var p in first.Pins) Hold(p);
            var widget = first.Pins.SingleOrDefault(Widget);
            if (widget != null) widgetWindows = WidgetWindows(widget);
            await Task.Delay(1200, stop);
            var second = Scan();
            // An observed live cohort, not a new-launch claim. No inherited lease or orphan adoption.
            var group = ExitGroup.AttachWidget(first.Pins, second.Pins, images[0].File, images[1].File, images[2].File, images[3].File);
            var main = held[group.Main.Id];
            if (!MainWindow(main, group.Main) || held.Values.Any(p => p.HasExited)) return "窗口未稳定，继续观察。";
            if (widget != null && !SameWindows(widget)) return "挂件窗口身份变化，继续观察。";
            report(widget == null ? "已跟踪抖音。请照常使用，隐藏窗口不会触发清理。" : "已跟踪抖音及本轮桌面挂件。");
            // Follow the same primary handle across tray transitions and renderer churn.
            // Do not grant any later arrival authority over the original residuals.
            bool updating = false;
            long last = Environment.TickCount64;
            while (!main.HasExited)
            {
                Check();
                updating |= Running("app_shell_updater");
                // If a widget is enabled while using the app, establish a new two-sample
                // cohort while the primary is still alive. Never add it during drain.
                if (!updating && (widget == null ? Running("douyin_widget") : held[widget.Id].HasExited || !SameWindows(widget)))
                    return "挂件成员变化，正在重新核对主窗口。";
                last = Environment.TickCount64;
                await Task.Delay(750, stop);
            }
            Check();
            if (Environment.TickCount64 - last > 3000 || updating || main.ExitCode != 0)
                return "观察中断、更新或主程序异常退出，已保留。";
            var clock = Stopwatch.StartNew();
            sentinel = new ExitSentinel(root, profile, first.Pins);
            report("已观察到原主程序正常结束，等待组件自行退出。");
            var aux = first.Pins.Where(p => p.File == images[0].File || p.File == images[1].File).Select(p => held[p.Id]).ToArray();
            while (aux.Any(p => !p.HasExited))
            {
                Check();
                if (clock.ElapsedMilliseconds >= 18000) return "仍有主程序或托盘，已保留。";
                await Task.Delay(250, stop);
            }
            var drain = new NativeDrain(first.Pins);
            var samples = Stopwatch.StartNew();
            DeskPin[]? stable = null;
            long since = 0;
            while (clock.ElapsedMilliseconds < 29000)
            {
                await Task.Delay(700, stop);
                long before = samples.ElapsedMilliseconds;
                var pins = Scan().Pins;
                long after = samples.ElapsedMilliseconds;
                if (stable == null || !stable.ToHashSet().SetEquals(pins)) { stable = pins; since = after; }
                if (!drain.Observe(before, after, pins)) continue;
                var targets = group.ObserveDeparture(main.ExitCode, clock.ElapsedMilliseconds, stable, pins, before - since);
                if (held.Values.Any(p => !targets.Any(t => t.Id == p.Id) && !p.HasExited)) throw new InvalidDataException();
                return await Settle(targets.OrderBy(p => p.File == profile.Residual).ToArray(), group);
            }
            return "未确认残留稳定，已保留。";
        }
    }
}

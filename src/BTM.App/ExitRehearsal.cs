using BTM.Core;
using Microsoft.Win32;
using System.Diagnostics;
using System.Security.Principal;

namespace BTM.App;

internal static partial class CatalogRuntime
{
    // A separate namespace: no future executor may consume a rehearsal preference.
    private const string Rehearsals = @"Software\BTM\ExitRehearsals";

    internal static void Rehearse(Form owner, OfflineProfile profile)
    {
        try
        {
            using var user = WindowsIdentity.GetCurrent();
            if (new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator) ||
                profile.Id != "douyin" || !profile.Current || profile.ManualClose || profile.TrackLauncher ||
                profile.Service != null || profile.Pair != null || profile.Tree != null || profile.Images.Length != 4 ||
                profile.Images[2].File != profile.Residual || profile.Images.Any(i => i.Signer != profile.Images[0].Signer))
                throw new InvalidDataException();
            using var lease = new Mutex(false, CatalogKeep.Lease, out bool first);
            if (!first) throw new InvalidOperationException();
            var binding = CatalogKeep.Binding(profile);
            var absent = ExitChoice.Read(null, binding);
            ExitChoice Read()
            {
                using var key = Registry.CurrentUser.OpenSubKey(Rehearsals);
                if (key == null || !key.GetValueNames().Contains(binding, StringComparer.OrdinalIgnoreCase))
                    return absent;
                if (key.GetValueKind(binding) != RegistryValueKind.String || key.GetValue(binding) is not string value)
                    throw new InvalidDataException();
                return ExitChoice.Read(value, binding);
            }
            var shown = Read();
            void Change(string mode)
            {
                if (Read() != shown) throw new InvalidOperationException();
                var next = shown.Change(Enum.Parse<ExitMode>(mode), true);
                using var key = Registry.CurrentUser.CreateSubKey(Rehearsals);
                key.SetValue(binding, next.Encode(), RegistryValueKind.String);
                if (Read() != next) throw new IOException();
                shown = next;
            }
            using var panel = new ExitPanel(() => Read() == shown ? shown.Mode.ToString() : "Unknown", Change,
                (token, progress) => PreviewExit(Form.ActiveForm ?? owner, profile, shown, Read, token, progress));
            panel.ShowDialog(owner);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            MessageBox.Show(owner, "需普通权限、独占适配窗口、有效档案和可读取的预演选择。未开始预演。", "退出预演");
        }
    }

    private static async Task<string> PreviewExit(Form owner, OfflineProfile profile, ExitChoice choice,
        Func<ExitChoice> read, CancellationToken token, IProgress<string> progress)
    {
        var protection = CatalogKeep.Read(profile);
        void Check()
        {
            token.ThrowIfCancellationRequested();
            if (!choice.Continues(read()) || !CatalogKeep.Read(profile).StillUnblocked(protection))
                throw new InvalidOperationException();
        }
        string? root = null;
        async Task<DeskPin[]> Scan()
        {
            Check();
            var row = await Task.Run(() => Inspect(profile), token);
            Check();
            if (!row.Current || row.ExternalNames != 0 || row.Root == null || (root ??= row.Root) != row.Root)
                throw new InvalidDataException();
            return row.Pins;
        }
        var held = new Dictionary<int, Process>();
        bool posted = false;
        try
        {
            var baseline = await Scan();
            if (baseline.Length != 0) return "启动前已有抖音组件。本轮不接管，不发关窗请求。";
            long boundary = DateTime.UtcNow.Ticks;
            progress.Report("已确认空基线。请在两分钟内自行打开抖音。不会自动关窗。 ");
            var clock = Stopwatch.StartNew();
            var images = profile.Images;
            DeskPin[] original;
            while (true)
            {
                await Task.Delay(1000, token);
                original = await Scan();
                if (clock.ElapsedMilliseconds >= 120000) return "等候超时，没有请求关窗。";
                if (original.Length != 0) break;
            }
            // Allow startup additions but never drop a first-generation member while arming.
            long startSeen = clock.ElapsedMilliseconds;
            DeskPin[] second;
            while (true)
            {
                if (original.Length > 60 || clock.ElapsedMilliseconds - startSeen >= 20000)
                    throw new InvalidDataException();
                foreach (var pin in original)
                {
                    if (held.ContainsKey(pin.Id)) continue;
                    var process = Process.GetProcessById(pin.Id);
                    held.Add(pin.Id, process);
                    _ = process.SafeHandle;
                    if (process.HasExited || process.StartTime.ToUniversalTime().Ticks != pin.Created)
                        throw new InvalidDataException();
                }
                await Task.Delay(1000, token);
                second = await Scan();
                if (original.Any(old => !second.Any(p => p.Id == old.Id && p.Created == old.Created && p.File == old.File)) ||
                    held.Values.Any(p => p.HasExited)) throw new InvalidDataException();
                if (original.Any(p => p.File == images[0].File && p.Window != 0) && original.ToHashSet().SetEquals(second)) break;
                original = second;
            }
            var group = new ExitGroup(baseline, original, second, images[0].File, images[1].File,
                images[2].File, images[3].File, boundary);
            var main = group.Main;
            if (original.Count(p => p.Window != 0) != 1) return "存在其他窗口，当前关窗入口不适用。";
            var approval = new DeskApproval(profile, root!, DeskAction.CloseWindow, original);
            if (MessageBox.Show(owner, "现在请求抖音原生关闭？可能实际退出。\n请先处理未完成的任务。预演不会结束后台组件。",
                "仅本次请求关窗", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return "已取消，没有请求关窗。";
            approval.Claim(profile, root, DeskAction.CloseWindow);
            var live = await Scan();
            approval.Consume(live);
            var primary = held[main.Id];
            var window = (nint)main.Window;
            Check();
            if (held.Values.Any(p => p.HasExited) || Pin(primary, Path.Combine(root!, main.File), images[0]) != main ||
                !HasOnlyExpectedWindows(main.Id, window) || !IsWindowEnabled(window)) throw new InvalidDataException();
            var thread = GetWindowThreadProcessId(window, out int pid);
            if (!DeskApproval.SameWindowOwner(main, pid, thread)) throw new InvalidDataException();
            clock.Restart();
            posted = PostMessage(window, 0x0010, 0, 0);
            if (!posted) return "Windows 未接受关窗请求。";
            progress.Report("关窗请求已入队，等待原实例退出。不会操作应用提示。 ");
            await primary.WaitForExitAsync(token).WaitAsync(TimeSpan.FromSeconds(15), token);
            if (primary.ExitCode != 0) return "主进程非正常返回。不推定退出成功。";
            await Task.Delay(1200, token);
            var first = await Scan();
            long start = clock.ElapsedMilliseconds;
            await Task.Delay(5100, token);
            var last = await Scan();
            long elapsed = clock.ElapsedMilliseconds;
            var remaining = group.Review(main, primary.ExitCode, elapsed, first, last, elapsed - start, false);
            var readback = new ExitReadback(remaining);
            ExitResult result;
            clock.Restart();
            do
            {
                var current = await Scan();
                result = readback.Observe(clock.ElapsedMilliseconds, current);
                if (result == ExitResult.Waiting) await Task.Delay(800, token);
            } while (result == ExitResult.Waiting);
            return $"原主进程退出码 0，稳定候选 {remaining.Length} 项。" + (result switch
            {
                ExitResult.Empty => "末段采样为空。",
                ExitResult.Remaining => "仍有原组件。",
                ExitResult.Reappeared => "发现同类组件再现。",
                ExitResult.Changed => "出现新成员或重开。",
                _ => "复查不完整。"
            }) + "预演未结束任何残留。";
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return (posted ? "关窗请求已入队，无法撤回。" : "未发送关窗请求。") +
                (token.IsCancellationRequested ? "已停止预演。" : "实例、时间或退出证据不完整，已停止。") + "未处理残留。";
        }
        finally { foreach (var p in held.Values) p.Dispose(); }
    }
}

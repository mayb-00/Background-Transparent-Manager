using BTM.Core;
using Microsoft.Win32;
using System.Diagnostics;
using System.Security.Principal;

namespace BTM.App;

internal static partial class CatalogRuntime
{
    // A separate namespace: no future executor may consume a rehearsal preference.
    private const string Rehearsals = @"Software\BTM\ExitRehearsals";

    internal static bool RehearsalProfile(OfflineProfile profile) => profile.Id == "douyin" &&
        profile.Images.Select(i => Path.GetFileName(i.File)).SequenceEqual(
            ["douyin.exe", "douyin_tray.exe", "douyin_guard.exe", "douyin_widget.exe"]) &&
        profile.Residual == profile.Images[2].File;

    internal static void Rehearse(Form owner, OfflineProfile profile)
    {
        try
        {
            using var user = WindowsIdentity.GetCurrent();
            if (new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator) ||
                !RehearsalProfile(profile) || !profile.Current || profile.ManualClose || profile.TrackLauncher ||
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
                (token, progress) => PreviewExit(profile, shown, Read, token, progress));
            panel.ShowDialog(owner);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            MessageBox.Show(owner, "需普通权限、独占适配窗口、有效档案和可读取的预演选择。未开始预演。", "退出预演");
        }
    }

    private static async Task<string> PreviewExit(OfflineProfile profile, ExitChoice choice,
        Func<ExitChoice> read, CancellationToken token, IProgress<string> progress)
    {
        if (!RehearsalProfile(profile) || choice.Binding != CatalogKeep.Binding(profile))
            return "预演选择与档案不符，未开始观察。";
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
        try
        {
            if (!protection.Readable || protection.Blocked) return "已设置始终保留或保护状态不明，未开始观察。";
            var baseline = await Scan();
            if (baseline.Length != 0) return "启动前已有抖音组件。本轮不接管，不发关窗请求。";
            long boundary = DateTime.UtcNow.Ticks;
            progress.Report("已确认空基线。请在两分钟内自行打开抖音。不会自动关窗。");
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
            if (clock.ElapsedMilliseconds - startSeen >= 20000) return "启动核验超时。";
            var group = new ExitGroup(baseline, original, second, images[0].File, images[1].File,
                images[2].File, images[3].File, boundary);
            var main = group.Main;
            var primary = held[main.Id];
            progress.Report("已记录窗口。请自行从抖音退出；最多等两分钟。隐藏到托盘不算退出。");
            var prior = original.ToDictionary(p => p.Id);
            clock.Restart();
            long previousPoll = 0;
            while (!primary.HasExited)
            {
                await Task.Delay(650, token);
                if (clock.ElapsedMilliseconds >= 120000) return "等候原进程退出超时。";
                if (primary.HasExited) break;
                long poll = clock.ElapsedMilliseconds;
                var current = await Scan();
                if (clock.ElapsedMilliseconds - previousPoll > 3000) return "等候期间采样有缺口，已停止。";
                previousPoll = poll;
                if (current.Any(p => !prior.TryGetValue(p.Id, out var old) || old.Created != p.Created || old.File != p.File))
                    return "等待中出现新成员或重开，已停止。";
                prior = current.ToDictionary(p => p.Id);
            }
            Check();
            long lastPollAge = clock.ElapsedMilliseconds - previousPoll;
            clock.Restart();
            if (primary.ExitCode != 0) return "主进程非正常返回。不推定退出成功。";
            var first = await Scan();
            if (lastPollAge + clock.ElapsedMilliseconds > 3000) return "退出前后采样有缺口，已停止。";
            if (first.Any(p => !prior.TryGetValue(p.Id, out var old) || old != p)) return "退场时出现新成员或身份变化。";
            long start = clock.ElapsedMilliseconds, previousStart = 0, sampleStart;
            DeskPin[] last;
            do
            {
                await Task.Delay(650, token);
                sampleStart = clock.ElapsedMilliseconds;
                last = await Scan();
                if (clock.ElapsedMilliseconds - previousStart > 3000) return "退场采样有缺口，未确认稳定。";
                previousStart = sampleStart;
                if (!first.ToHashSet().SetEquals(last)) return "观察期成员变化，可能重开或自然退场。";
            } while (sampleStart - start < 5000);
            var remaining = group.ObserveDeparture(primary.ExitCode, clock.ElapsedMilliseconds, first, last, sampleStart - start);
            var readback = new ExitReadback(remaining);
            ExitResult result;
            clock.Restart();
            do
            {
                long before = clock.ElapsedMilliseconds;
                var current = await Scan();
                result = readback.Observe(before, clock.ElapsedMilliseconds, current);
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
            return token.IsCancellationRequested ? "已停止预演。" : "实例、时间或退出证据不完整，已停止。未处理残留。";
        }
        finally { foreach (var p in held.Values) p.Dispose(); }
    }
}

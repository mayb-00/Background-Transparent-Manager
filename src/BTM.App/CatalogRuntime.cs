using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;
using BTM.Core;

namespace BTM.App;

internal sealed record DeskRow(OfflineProfile Profile, string? Root, DeskPin[] Pins, string State, bool Verified)
{
    internal int ExternalNames { get; init; }
    internal KeepMark? Protection { get; init; }
    internal bool Current => Verified && Profile.Current;
    internal DeskPin? Window => Current && !Profile.ManualClose && Pins.Count(p => p.Window != 0) == 1 && Pins.Any(p => p.Window != 0 && p.File == Profile.Images[0].File)
        ? Pins.Single(p => p.Window != 0) : null;
    internal CatalogRuntime.HomeWitness? Witness { get; init; }
    internal DeskPin? VerifiedRoot { get; init; }
    internal DeskPin? TreeRoot => !Current ? null : Witness != null ? Witness.Select(this) : VerifiedRoot;
    internal bool CanFinish => Current && DeskApproval.CanFinish(Profile, Pins);
}

internal static partial class CatalogRuntime
{
    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(SafeProcessHandle process, uint access, out SafeAccessTokenHandle token);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int id);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(SafeProcessHandle process, int flags, System.Text.StringBuilder name, ref int size);
    private static string? Image(Process p)
    {
        using var handle = OpenProcess(0x1000, false, p.Id);
        int size = 1024;
        var path = new System.Text.StringBuilder(size);
        return !handle.IsInvalid && QueryFullProcessImageName(handle, 0, path, ref size) ? path.ToString() : null;
    }
    private static readonly StringComparison Eq = StringComparison.OrdinalIgnoreCase;
    internal static OfflineCatalog Load()
    {
        using var pin = typeof(CatalogRuntime).Assembly.GetManifestResourceStream("BTM.Edition.pin") ??
            throw new InvalidOperationException("此构建未绑定离线适配包。公开版不加载外部治理知识。");
        byte[] trust = new byte[123];
        pin.ReadExactly(trust);
        if (pin.ReadByte() != -1) throw new InvalidDataException();
        static byte[] Read(string name, int limit)
        {
            using var f = File.OpenRead(Path.Combine(AppContext.BaseDirectory, name));
            if (f.Length > limit) throw new InvalidDataException();
            byte[] bytes = new byte[f.Length];
            f.ReadExactly(bytes);
            return bytes;
        }
        return OfflineCatalog.Verify(Read("edition.json", 262144), Read("edition.sig", 64), trust);
    }
    private static void Verify(string root, ImageStamp stamp)
    {
        var path = Path.Combine(root, stamp.File);
        var current = Path.GetPathRoot(path)!;
        foreach (var part in path[current.Length..].Split('\\'))
        {
            current = Path.Combine(current, part);
            if (File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint)) throw new InvalidDataException();
        }
        using var input = File.OpenRead(path);
        if (!Convert.ToHexString(SHA256.HashData(input)).Equals(stamp.Digest, Eq) || !WindowsApi.SignedBy(path, stamp.Signer))
            throw new InvalidDataException();
    }
    private static bool Owner(Process p)
    {
        using var self = Process.GetCurrentProcess();
        if (p.SessionId == 0 || p.SessionId != self.SessionId || !OpenProcessToken(p.SafeHandle, 8, out var token)) return false;
        using (token)
        using (var owner = new WindowsIdentity(token.DangerousGetHandle()))
        using (var user = WindowsIdentity.GetCurrent()) return owner.User != null && owner.User == user.User;
    }
    private static DeskPin Pin(Process p, string path, ImageStamp stamp, bool parent = false)
    {
        if (p.HasExited || !Owner(p) || !path.Equals(p.MainModule?.FileName, Eq)) throw new InvalidDataException();
        var pin = new DeskPin(p.Id, p.StartTime.ToUniversalTime().Ticks, stamp.File, WindowGate.Check(p, out uint thread).ToInt64(), thread, parent ? ObservedParent.Read(p) : 0);
        if (p.HasExited) throw new InvalidDataException();
        return pin;
    }
    // Keep collection and final validation identical. Even a plain single-residual
    // profile needs its original parent evidence for a future generation-bound handoff.
    private static bool NeedsParent(OfflineProfile profile, ImageStamp image) =>
        profile.Tree != null || profile.Pair != null || image.File == profile.Residual ||
        profile.Id == "douyin" && profile.Images.Length == 4 && image == profile.Images[3];

    internal static DeskRow Inspect(OfflineProfile profile)
    {
        string? root = null;
        try
        {
            var roots = DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady)
                .Select(d => Path.Combine(d.Name, profile.Folder)).Where(Directory.Exists).ToArray();
            if (roots.Length != 1) return new(profile, null, [], roots.Length == 0 ? "未找到已知安装位置" : "多个候选，保留", false);
            root = roots[0];
            var entry = profile.Images[0];
            Verify(root, entry);
            if (FileVersionInfo.GetVersionInfo(Path.Combine(root, entry.File)).FileVersion != profile.Version) throw new InvalidDataException();
            if (!ServiceInactive(root, profile)) return new(profile, root, [], "系统服务在运行或身份不明，保留并单独复核", false);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { entry.File };
            var pins = new List<DeskPin>();
            int externalNames = 0;
            var scanUtc = DateTime.UtcNow;
            var all = Process.GetProcesses();
            try
            {
                foreach (var p in all)
                {
                    var path = Image(p);
                    if (path == null)
                    {
                        var same = profile.Images.Where(i => Path.GetFileNameWithoutExtension(i.File).Equals(p.ProcessName, Eq)).ToArray();
                        if (same.Length == 0) continue;
                        foreach (var stamp in same)
                        {
                            if (seen.Add(stamp.File)) Verify(root, stamp);
                            if (!ExternalImage.Outside(p.Id, Path.GetFileName(stamp.File), Path.Combine(root, stamp.File), scanUtc))
                                return new(profile, root, [], "同名进程路径未知，保留", false);
                        }
                        externalNames++;
                        continue;
                    }
                    if (!path.StartsWith(root + "\\", Eq)) continue;
                    var image = profile.Images.Single(i => Path.Combine(root, i.File).Equals(path, Eq));
                    if (seen.Add(image.File)) Verify(root, image);
                    pins.Add(Pin(p, path, image, NeedsParent(profile, image)));
                }
            }
            finally { foreach (var p in all) p.Dispose(); }
            string state = pins.Count == 0 ? "本次未见组件" : pins.Any(p => p.Window != 0) ? "有窗口，先正常退出" :
                pins.Any(p => p.File == entry.File) ? "主程序仍在，核对托盘" : "仅见后台，需核对";
            var row = new DeskRow(profile, root, [.. pins], state, true) { ExternalNames = externalNames };
            if (row.Current && profile.Pair?.Select(profile, row.Pins) != null) return row with { State = "已识别独立组件与报告进程，需分步确认" };
            if (row.Current && profile.Tree?.Select(row.Pins) is { } treeRoot)
                row = Marked(treeRoot.Id, profile.Tree.Marker) ? row with { VerifiedRoot = treeRoot } :
                    row with { State = "需要原窗口在场记录，保留" };
            return !row.Current ? row with { State = "行为版本待复验 · " + state } : row.TreeRoot != null ? row with { State = "后台组，需核对任务" } : row.CanFinish ? row with { State = "独立残留候选，需确认" } : row;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return new(profile, root, [], "版本、签名、实例或范围待复核", false); }
    }
    internal static DeskRow[] Scan() => Load().Profiles.Select(Inspect).ToArray();
    internal static DeskRow[] Preview()
    {
        var profiles = Load().Profiles;
        var hints = HintScan(profiles);
        return profiles.Select(p => new DeskRow(p, null, [], hints[p.Id].Describe(), false)).ToArray();
    }
    internal static CatalogHints HintScan(OfflineProfile[] profiles)
    {
        var hints = new CatalogHints(profiles);
        var processes = Process.GetProcesses();
        try
        {
            foreach (var process in processes)
            {
                string? image = Image(process);
                hints.Add(image, image == null ? process.ProcessName + ".exe" : null);
            }
        }
        finally { foreach (var process in processes) process.Dispose(); }
        return hints;
    }
    internal static DeskRow Refresh(DeskRow old)
    {
        var next = Inspect(old.Profile);
        if (!next.Current || next.Root != old.Root) throw new InvalidOperationException("安装或进程身份无法复核。");
        return next;
    }
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int pid);
    [DllImport("user32.dll")] private static extern bool IsWindowEnabled(nint window);
    [DllImport("user32.dll", EntryPoint = "PostMessageW")] private static extern bool PostMessage(nint window, uint message, nint w, nint l);
    private delegate bool EnumProc(nint window, nint data);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc callback, nint data);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    private static bool HasOnlyExpectedWindows(int id, nint expected)
    {
        bool found = expected == 0;
        bool complete = EnumWindows((window, _) =>
        {
            if (!IsWindowVisible(window)) return true;
            if (GetWindowThreadProcessId(window, out int owner) == 0) return false;
            if (owner != id) return true;
            if (window != expected) return false;
            found = true;
            return true;
        }, 0);
        return complete && found;
    }
    private static void CheckIndependent(Process target, ResidualProgress? receipt = null)
    {
        // Verify no service registration currently owns this PID and no direct children are live.
        if (receipt != null) receipt.Phase = "无法完成服务与子进程核对";
        dynamic locator = Activator.CreateInstance(Type.GetTypeFromProgID("WbemScripting.SWbemLocator", true)!)!;
        dynamic services = locator.ConnectServer(".", @"root\cimv2");
        foreach (var (query, label) in new[] {
            ($"SELECT ProcessId FROM Win32_Service WHERE ProcessId={target.Id}", "系统服务关联"),
            ($"SELECT ProcessId FROM Win32_Process WHERE ParentProcessId={target.Id}", "直接子进程记录") })
        {
            if (receipt != null) receipt.Phase = $"未能核实{label}";
            dynamic result = services.ExecQuery(query);
            int count = result.Count;
            if (count < 0) throw new InvalidDataException();
            if (count == 0) continue;
            if (receipt != null) receipt.Phase = $"检测到{label}，已保留";
            throw new InvalidOperationException("检测到服务或子进程，保留。");
        }
        if (receipt != null) receipt.Phase = "最终核对实例、窗口及授权时限";
    }
    // A launcher is never inferred from a host scan. Its handle lives only in the initiating desk.
    internal sealed class Launcher : IDisposable
    {
        private readonly Process process;
        private readonly DeskPin root;
        private readonly string folder, id, digest;
        private DeskPin? closed;
        private LauncherReview? review;
        private int parent;
        private bool spent;
        private readonly long started = Environment.TickCount64;
        internal Launcher(DeskRow row)
        {
            using var user = WindowsIdentity.GetCurrent();
            if (!row.Current || !row.Profile.TrackLauncher || row.Root == null || row.Pins.Length != 0 ||
                new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator)) throw new InvalidOperationException();
            folder = row.Root; id = row.Profile.Id;
            var image = row.Profile.Images[0];
            digest = image.Digest;
            string path = Path.Combine(folder, image.File);
            using var file = File.OpenRead(path);
            if (Refresh(row).Pins.Length != 0) throw new InvalidOperationException();
            process = Process.Start(new ProcessStartInfo(path) { WorkingDirectory = folder, UseShellExecute = false })
                ?? throw new InvalidOperationException();
            try
            {
                _ = process.SafeHandle;
                root = Pin(process, path, image);
                if (root.Window != 0) throw new InvalidOperationException();
            }
            catch { process.Dispose(); throw; }
        }
        private bool Matches(DeskRow row) => !spent && row.Current && row.Profile.TrackLauncher &&
            row.Profile.Id == id && row.Root == folder && row.Profile.Images[0].Digest == digest &&
            Environment.TickCount64 - started < 3600000 && !process.HasExited && row.Pins.Contains(root);
        internal void Observe(DeskRow row)
        {
            if (row.Profile.Id != id || spent) return;
            review?.Observe(row.Pins);
            if (!Matches(row) || review is { MayReview: false }) spent = true;
        }
        internal LauncherReview? NoteClose(DeskRow row, DeskPin child, int observedParent, long postedAt)
        {
            if (row.Profile.Id != id || spent) return null;
            if (review != null || !Matches(row) || child.Id == root.Id || observedParent != root.Id ||
                child.File != root.File || child.Created <= root.Created || child != row.Window)
            {
                spent = true;
                return null;
            }
            closed = child;
            parent = observedParent;
            return review = new LauncherReview(root, postedAt);
        }
        internal bool Ready(DeskRow row) => review?.MayReview == true && closed != null &&
            row.Pins.Length == 1 && Matches(row);
        internal async Task Finish(DeskRow row, DeskApproval approval)
        {
            if (!Ready(row)) throw new InvalidOperationException();
            spent = true;
            var image = row.Profile.Images[0];
            string path = Path.Combine(folder, root.File);
            using var file = File.OpenRead(path);
            CheckIndependent(process);
            if (!Refresh(row).Pins.SequenceEqual(row.Pins)) throw new InvalidOperationException();
            await Task.Delay(2000);
            AudioActivity.RequireNoActiveAudio(row);
            var live = Refresh(row);
            CheckIndependent(process);
            if (Pin(process, path, image) != root || !HasOnlyExpectedWindows(root.Id, 0) ||
                StudyLibrary.Load(true).Any(pair => pair.Rule.Components.Any(c => Path.GetFileName(c.File).Equals(Path.GetFileName(path), Eq))))
                throw new InvalidOperationException();
            approval.ConsumeLauncher(live.Pins, root, closed!, parent);
            process.Kill(false);
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(4));
        }
        public void Dispose() { spent = true; process.Dispose(); }
    }
    internal static async Task<string> Execute(DeskRow row, DeskAction action, DeskApproval approval, Launcher? launcher,
        ResidualProgress? receipt = null)
    {
        LauncherReview? postedReview = null;
        approval.Claim(row.Profile, row.Root, action);
        using var user = WindowsIdentity.GetCurrent();
        if (new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator)) throw new InvalidOperationException("请使用普通权限。");
        using var lease = new Mutex(false, CatalogKeep.Lease, out bool first);
        if (!first) throw new InvalidOperationException("另一项操作未结束。");
        CatalogKeep.RequireUnchanged(row);
        if (!row.Current || row.Root == null) throw new InvalidDataException();
        if (action == DeskAction.FinishParent)
        {
            await FinishParent(row, approval);
            await Task.Delay(3500);
        }
        else if (action == DeskAction.FinishTreeRoot)
        {
            await FinishTreeRoot(row, approval);
            await Task.Delay(3500);
        }
        else if (action == DeskAction.FinishLauncher)
        {
            if (launcher == null) throw new InvalidOperationException();
            await launcher.Finish(row, approval);
        }
        else if (action == DeskAction.RequestExit)
        {
            if (receipt is not { IsMenu: true }) throw new InvalidDataException();
            try { await NativeExit.WaitForMenu(row, approval, receipt); }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                // A provider can throw after delivering the command. Keep the exact call stage
                // and fall through to the same read-only recheck, never suggest a second exit.
            }
        }
        else
        {
            if (receipt != null) receipt.Phase = "核对原进程与文件";
            if (action == DeskAction.CloseWindow && receipt is not { IsClose: true }) throw new InvalidDataException();
            var pin = action switch { DeskAction.CloseWindow => row.Window, DeskAction.FinishResidual when row.CanFinish => row.Pins.Single(),
                _ => null } ?? throw new InvalidDataException();
            using var p = Process.GetProcessById(pin.Id);
            _ = p.SafeHandle;
            var image = row.Profile.Images.Single(i => i.File == pin.File);
            var path = Path.Combine(row.Root, pin.File);
            using var stableFile = File.OpenRead(path);
            bool Valid() => Pin(p, path, image, NeedsParent(row.Profile, image)) == pin;
            if (!Valid()) throw new InvalidDataException();
            if (action == DeskAction.CloseWindow)
            {
                receipt!.Phase = "核对音频、实例和授权";
                AudioActivity.RequireNoActiveAudio(row);
                approval.Consume(Refresh(row).Pins);
                int parent = launcher == null ? 0 : ObservedParent.Read(p);
                var window = (nint)pin.Window;
                receipt.Phase = "最终核对原窗口与线程";
                if (!Valid() || !HasOnlyExpectedWindows(pin.Id, window) || !IsWindowEnabled(window))
                    throw new InvalidOperationException();
                uint thread = GetWindowThreadProcessId(window, out int pid);
                if (!DeskApproval.SameWindowOwner(pin, pid, thread)) throw new InvalidOperationException();
                receipt.EnterCall();
                bool posted = PostMessage(window, 0x0010, 0, 0);
                receipt.Posted(posted);
                if (posted) postedReview = launcher?.NoteClose(row, pin, parent, Environment.TickCount64);
            }
            else
            {
                // A signed recommendation is not an authorization. Only the one confirmed singleton may be dispatched.
                var instance = new Instance(pin.Id, Path.GetFileName(path), Role.Background, row.Profile.Name, path);
                var owned = new PreservedInstance(instance, pin.Created);
                PreservedInstance[] Scope() => Refresh(row).Pins switch
                {
                    [] => [], [var only] when only == pin => [owned], _ => throw new InvalidOperationException("出现新实例，已停止。")
                };
                if (receipt != null) receipt.Phase = "核对组件范围";
                var batch = new ResidualBatch([instance], [], [owned], [instance]);
                await batch.RunAsync(Scope, _ => p.HasExited, _ => Valid(), async (_, step) =>
                {
                    if (step == ResidualStep.RequestClose) return false; // no visible main window
                    if (receipt != null) receipt.Phase = "核对共享组件与服务";
                    if (StudyLibrary.Load(true).Any(pair => pair.Rule.Components.Any(c =>
                        Path.GetFileName(c.File).Equals(instance.File, Eq)))) throw new InvalidDataException();
                    CheckIndependent(p, receipt);
                    if (receipt != null) receipt.Phase = "核对音频与保护设置";
                    AudioActivity.RequireNoActiveAudio(row);
                    if (receipt != null) receipt.Phase = "最终核对实例、窗口及授权时限";
                    var live = Refresh(row);
                    // Not atomic with Windows service changes. Fail on either side of the slow full scan.
                    approval.ConsumeResidual(live.Pins, () =>
                    {
                        CheckIndependent(p, receipt);
                        return Valid() && HasOnlyExpectedWindows(pin.Id, 0);
                    });
                    receipt?.EnterCall();
                    p.Kill(false);
                    receipt?.Returned();
                    await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(4));
                    receipt?.ObservedExit();
                    return true;
                }, () => Task.Delay(500), CancellationToken.None, allowAdapterFallback: true);
            }
        }
        // Never dispatch twice. Process teardown may race the first read; settle before reobserving.
        await Task.Delay(1200);
        return await Recheck(row, launcher, postedReview);
    }
    internal static async Task<string> FollowManualExit(DeskRow row, Launcher? launcher, CancellationToken token,
        IProgress<string> progress)
    {
        long until = Environment.TickCount64 + 35000;
        while (until - Environment.TickCount64 is > 0 and var remaining)
        {
            await Task.Delay((int)Math.Min(2000, remaining), token);
            token.ThrowIfCancellationRequested();
            if (Environment.TickCount64 >= until) break;
            var next = Inspect(row.Profile);
            launcher?.Observe(next);
            token.ThrowIfCancellationRequested();
            if (!next.Current || next.Root != row.Root) return "应用身份未能确认，已停止引导。";
            if (Environment.TickCount64 >= until) break;
            var step = DeskReview.Follow(row.Profile, row.Pins, next.Pins);
            if (step == ManualStep.Stop) return "出现新实例或身份变化，已停止观察，请刷新。";
            if (step != ManualStep.Recheck) continue;
            progress.Report("已进入两次间隔复查。停止引导不会撤销你在原应用中的操作。");
            return "自行退出复核：" + await Recheck(row, launcher, token: token, progress: progress);
        }
        return "35 秒引导已到期，未确认退出。请按需重新核验。";
    }
    internal static async Task<string> Recheck(DeskRow row, Launcher? launcher = null, LauncherReview? postedReview = null,
        CancellationToken token = default, IProgress<string>? progress = null)
    {
        if (postedReview != null && (token.CanBeCanceled || progress != null)) throw new InvalidOperationException();
        DeskPin[]? Sample(DeskRow snapshot) => row.Root != null && snapshot.Current && snapshot.Root == row.Root ? snapshot.Pins : null;
        token.ThrowIfCancellationRequested();
        var first = Inspect(row.Profile);
        long start = Environment.TickCount64;
        if (postedReview == null) launcher?.Observe(first);
        token.ThrowIfCancellationRequested();
        progress?.Report("首次采样已结束，正在等待第二次采样。尚无复查结论。");
        await Task.Delay(5200, token);
        token.ThrowIfCancellationRequested();
        var last = Inspect(row.Profile);
        long end = Environment.TickCount64;
        if (postedReview == null) launcher?.Observe(last);
        else postedReview.Complete(Sample(first), start, Sample(last), end);
        token.ThrowIfCancellationRequested();
        string result = DeskReview.Compare(Sample(row), Sample(first), Sample(last), end - start) switch
        {
            DeskOutcome.TwiceEmpty => "间隔复查均未见已知组件。",
            DeskOutcome.LateExit => "稍后已退出，建议再次复查。",
            DeskOutcome.Remaining => $"仍有 {last.Pins.Length} 项，核对托盘或提示。",
            DeskOutcome.Changed => "出现新实例或身份变化，已保留，未追清。",
            _ => "采样或身份信息不完整，请刷新后重新复查。"
        };
        return postedReview is { MayReview: false } ? result + " 本次跟踪未通过双次核对，不提供启动器收尾。" : result;
    }
}

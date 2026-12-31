using System.Security.Principal;
using BTM.Core;

namespace BTM.App;

internal sealed partial class LifeDesk(LifeView view, OfflineProfile[] apps)
{
    private readonly LifeTrack[] tracks = apps.Select(_ => new LifeTrack()).ToArray();
    private readonly Queue<string>[] history = apps.Select(_ => new Queue<string>()).ToArray();
    private readonly string?[] previous = new string?[apps.Length];
    private readonly bool[] paused = new bool[apps.Length];
    private readonly string[] login = new string[apps.Length];
    private readonly Dictionary<string, string?> roots = new();
    private Dictionary<string, string?>? players;
    private readonly LifeCard?[] layouts = apps.Select(p =>
    {
        try { return LifeCard.Load(p); }
        catch (Exception e) when (e is not OutOfMemoryException) { return null; }
    }).ToArray();
    private readonly LifeCard?[] startup = apps.Select(p =>
    {
        try { return LifeCard.Load(p, login: true); }
        catch (Exception e) when (e is not OutOfMemoryException) { return null; }
    }).ToArray();
    private readonly string[] receipts = new string[apps.Length];
    private bool busy;
    private readonly string?[] checks = new string?[apps.Length];
    private readonly bool[] checking = new bool[apps.Length];

    // A stored receipt is not evidence that the native setting is still in effect.
    private void RefreshChoice(int i)
    {
        string id = layouts[i]?.Slot ?? "life-" + apps[i].Id;
        string state = layouts[i] is { } layout ? "可管理" + layout.Title : "仅观察";
        receipts[i] = "";
        if (apps[i].Id is not ("douyin" or "wps-office"))
        {
            try
            {
                if (apps[i].Id == "bilibili" && PreferenceStore.Load("life-bilibili-login") is { } saved)
                {
                    if (PreferenceReceipt.Decode(saved).App != "life-bilibili-login") throw new InvalidDataException();
                    state = "开机启动有恢复记录";
                    receipts[i] = "开机启动原值：开启。当前值未核实。" + (startup[i] == null ? "缺少适配，请保留记录。" : "请进入原生开机启动核对。") + "\r\n";
                }
                if (apps[i].Id == "thunder" && PreferenceStore.Load(id == "life-thunder-links" ? "life-thunder" : "life-thunder-links") != null)
                {
                    state = "另有恢复记录";
                    receipts[i] = "另有未适配的迅雷设置记录，请保留。\r\n";
                }
                if (PreferenceStore.Load(id) is { } raw)
                {
                    var receipt = PreferenceReceipt.Decode(raw);
                    if (receipt.App != id) throw new InvalidDataException();
                    state = "有恢复记录";
                    string original = receipt.Original switch { "tray" => "最小化到托盘", "on" => "链接识别开启", _ => "退出程序" };
                    receipts[i] += $"记录中的原值：{original}。当前值未核实。" +
                        (layouts[i] == null ? "缺少适配，请保留记录。" :
                            "请先打开软件设置页。点击读取和确认恢复后，都要在 30 秒内切回该页，保持布局不变，鼠标移开选项。恢复时见微可能移动鼠标并点击选项。") + "\r\n";
                }
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                state = "恢复记录无法核实";
                receipts[i] = "无法核实恢复记录，请勿覆盖或删除。\r\n";
            }
        }
        view.Apps.Items[i].SubItems[2].Text = (paused[i] ? "观察暂停 · " : "") + state;
    }
    private int Selected => view.Apps.SelectedIndices.Count == 1 ? view.Apps.SelectedIndices[0] : -1;

    internal static int Open(bool hidden = false)
    {
        using var user = WindowsIdentity.GetCurrent();
        if (new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator)) return 2;
        try
        {
            using var request = new EventWaitHandle(false, EventResetMode.AutoReset, LifeTray.ShowEvent);
            using var lease = new Mutex(false, @"Local\BTM.LifeDesk", out bool first);
            if (!first)
            {
                if (!hidden) request.Set();
                return 0;
            }
            var apps = CatalogRuntime.Load().Profiles.Where(p => p.Id is "bilibili" or "qqlive" or "iqiyi" or
                "qqmusic" or "thunder" or "netease-music" or "douyin" or "wps-office").ToArray();
            if (apps.Length == 0) throw new InvalidDataException();
            using var view = new LifeView();
            using var tray = new LifeTray(view, hidden, request);
            var desk = new LifeDesk(view, apps);
            desk.Controls(tray);
            desk.Run();
            return 0;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            MessageBox.Show("无法打开启动与退出面板，请检查受审资料是否齐全。", "见微");
            return 2;
        }
    }

    private void Run()
    {
        using var timer = new System.Windows.Forms.Timer { Interval = 1500 };
        foreach (var p in apps) view.Apps.Items.Add(new ListViewItem(new[] { p.Name, "正在核对", "仅观察" }));
        for (int i = 0; i < apps.Length; i++) { LoadPause(i); RefreshChoice(i); }
        view.Login.Text = "核对登录入口";
        view.CheckViewer.Click += async (_, _) =>
        {
            int i = Selected;
            if (i < 0 || apps[i].Id is not ("thunder" or "iqiyi" or "qqlive") || paused[i] || busy || checking[i]) return;
            checking[i] = true;
            checks[i] = "单次核对进行中，完成前不能暂停此项。\r\n";
            Show();
            try
            {
                string result = await Task.Run(() => apps[i].Id == "thunder" ? LinkViewer.Inspect(apps[i]) : PlayerAudio.Inspect(apps[i]));
                checks[i] = $"{DateTime.Now:HH:mm:ss} 单次核对：{result}\r\n";
            }
            finally { checking[i] = false; if (!view.IsDisposed) Show(); }
        };
        view.NativeLogin.Click += (_, _) =>
        {
            int i = Selected;
            if (i < 0 || busy || paused[i] || startup[i] is not { } card) return;
            using var form = new LifeChoice(apps[i], card);
            form.ShowDialog(view);
            login[i] = "";
            RefreshChoice(i);
            Show();
        };
        view.ExitPanel.Text = "原生关闭行为…";
        view.ExitPanel.Click += (_, _) =>
        {
            int i = Selected;
            if (i < 0 || layouts[i] is not { } card || busy) return;
            using var form = new LifeChoice(apps[i], card);
            form.ShowDialog(view);
            RefreshChoice(i);
            Show();
        };
        view.Status.Text = "只读观察 · 仅匹配档案路径，不验证版本，不处理进程。";
        view.Apps.SelectedIndexChanged += (_, _) => Show();
        view.Pause.Click += (_, _) =>
        {
            int i = Selected;
            if (i < 0 || busy || checking[i]) return;
            ChangePause(i);
            checks[i] = null;
            history[i].Clear();
            tracks[i].Observe(0, null, 0, true);
            view.Apps.Items[i].SubItems[1].Text = paused[i] ? "—" : "重新核对";
            RefreshChoice(i);
            Show();
        };
        view.Login.Click += async (_, _) => await Tick(Selected);
        view.RefreshNow.Click += async (_, _) => await Tick(refreshPaths: true);
        timer.Tick += async (_, _) => await Tick();
        view.Shown += async (_, _) => { view.Apps.Items[0].Selected = true; await Tick(); if (!view.IsDisposed) timer.Start(); };
        Application.Run(view);
    }

    private void Show()
    {
        int i = Selected;
        view.Login.Enabled = i >= 0 && !busy && !paused[i];
        view.Pause.Enabled = i >= 0 && !busy && !checking[i] && !unavailable[i];
        view.ResumeChecks.Visible = i >= 0 && brakes[i].Locked;
        view.ResumeChecks.Enabled = i >= 0 && !paused[i] && !busy;
        view.ExitPanel.Enabled = i >= 0 && !busy && layouts[i] != null;
        view.ExitPanel.Text = i >= 0 && layouts[i]?.Links == true ? "原生链接识别…" : "原生关闭行为…";
        view.RefreshNow.Enabled = !busy;
        view.NativeLogin.Visible = i >= 0 && startup[i] != null;
        view.NativeLogin.Enabled = i >= 0 && !busy && !paused[i];
        bool thunder = i >= 0 && apps[i].Id == "thunder";
        bool player = i >= 0 && apps[i].Id is "iqiyi" or "qqlive";
        view.CheckViewer.Text = player ? "核对播放器音频" : "核对监听窗口";
        view.CheckViewer.Visible = player || thunder;
        view.CheckViewer.Enabled = (player || thunder) && !paused[i] && !busy && !checking[i];
        if (i < 0) { view.Detail.Clear(); return; }
        view.Pause.Text = paused[i] ? "恢复观察" : "暂停观察";
        string text = $"{apps[i].Name} · 档案版本 {apps[i].ReviewedVersion} · 观察仅匹配档案路径，不验证版本。\r\n间隔采样可能漏掉短命进程；路径匹配不证明任务结束。\r\n" +
            (unavailable[i] ? "暂停记录异常，本次已停止观察。\r\n" : "") +
            (brakes[i].Locked ? "30 秒内采样到三次整组重现，已进入本次保护。不能据此判定异常复起。\r\n" : "") +
            checks[i] + (thunder ? "核对监听窗口只查窗口归属，不读取剪贴板内容。\r\n" : player ? "只核对本地播放器的音频会话状态，不录音。\r\n" : "") +
            (layouts[i] is { } card ? $"可管理{card.Title}：{card.Route}\r\n" : "") +
            (startup[i] is { } run ? $"可管理开机启动：{run.Route}\r\n" : "") +
            receipts[i] + (paused[i] ? "暂停仅停止观察，不撤销原生设置；保留本次重现计数。\r\n" : "") +
            string.Join("\r\n", history[i].Reverse()) + "\r\n" + login[i];
        if (view.Detail.Text != text) view.Detail.Text = text;
    }

    private async Task Tick(int check = -1, bool refreshPaths = false)
    {
        if (busy || view.IsDisposed) return;
        if (refreshPaths)
            for (int i = 0; i < apps.Length; i++) RefreshChoice(i);
        busy = true;
        Show();
        try
        {
            var batch = await Task.Run(() =>
            {
                var active = apps.Where((_, i) => !paused[i]).ToArray();
                if (refreshPaths) roots.Clear();
                foreach (var p in active)
                    if (!roots.ContainsKey(p.Id)) roots[p.Id] = CatalogDrift.ObservationRoot(p);
                string? info = null;
                if (check >= 0)
                {
                    try { info = CatalogLogin.Describe(apps[check]); }
                    catch (Exception e) when (e is not OutOfMemoryException) { info = "本次登录入口核对失败。"; }
                }
                if (players == null || refreshPaths) players = LifeObservers.Read(apps);
                var pulse = new LifePulse(roots, players);
                var groups = pulse.Sample(active);
                var thunder = active.FirstOrDefault(p => p.Id == "thunder");
                bool newTask = thunder != null && roots[thunder.Id] is { } root &&
                    LifePulse.NewTask(Path.Combine(root, thunder.Images[0].File));
                return (info, groups, pulse.PlayerSeen, newTask, visible: groups.ToDictionary(x => x.Key, x => x.Value == null ? 0 : LifePulse.Visible(x.Value)));
            });
            if (view.IsDisposed) return;
            if (check >= 0) login[check] = batch.info!.ReplaceLineEndings("\r\n");
            long now = Environment.TickCount64;
            for (int i = 0; i < apps.Length; i++)
            {
                if (paused[i]) continue;
                string id = apps[i].Id;
                var group = batch.groups[id];
                brakes[i].Observe(now, group, false);
                string reason = tracks[i].Observe(now, group, batch.visible[id], false);
                bool task = id == "thunder" && batch.newTask;
                if (task) reason = "发现迅雷“新建任务”窗口，保留当前实例。可能是复制链接、浏览器接管或手动新建，不能据此认定已经下载。" +
                    (group == null ? "进程组仍未核实。" : "");
                bool player = batch.PlayerSeen.Contains(id);
                if (player) reason = "另见本地播放器路径；只观察，不能凭入口退出判定播放结束。" + reason;
                if (players != null && players.TryGetValue(id, out var path) && path == null)
                    reason = "本地播放器档案未核实，请刷新。" + reason;
                view.Apps.Items[i].SubItems[1].Text = task ? (group == null ? "新建任务 · 组未知" : "新建任务 · 保留") : player ? "另见本地播放器" :
                    group == null ? "未能核实" : $"{group.Length} 个匹配进程";
                var events = history[i];
                if (events.Count == 0 || previous[i] != reason)
                {
                    previous[i] = reason;
                    if (events.Count == 8) events.Dequeue();
                    events.Enqueue($"{DateTime.Now:HH:mm:ss}  {reason}");
                }
            }
            view.Status.Text = $"{DateTime.Now:HH:mm:ss} · 仅匹配档案路径，不验证版本，来源未确认，不执行清理。";
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            if (!view.IsDisposed)
            {
                view.Status.Text = "本次采样不完整，未执行操作。";
                foreach (var t in tracks) t.Observe(0, null, 0, false);
                foreach (var b in brakes) b.Observe(Environment.TickCount64, null, false);
                foreach (ListViewItem item in view.Apps.Items) item.SubItems[1].Text = "未知";
            }
        }
        finally { busy = false; if (!view.IsDisposed) Show(); }
    }
}

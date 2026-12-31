using System.Security.Principal;
using BTM.Core;

namespace BTM.App;

internal sealed class LifeDesk(LifeView view, OfflineProfile[] apps)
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
    private bool busy;
    private int Selected => view.Apps.SelectedIndices.Count == 1 ? view.Apps.SelectedIndices[0] : -1;

    internal static int Open()
    {
        using var user = WindowsIdentity.GetCurrent();
        using var lease = new Mutex(false, @"Local\BTM.LifeDesk", out bool first);
        if (!first || new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator)) return 2;
        try
        {
            var apps = CatalogRuntime.Load().Profiles.Where(p => p.Id is "bilibili" or "qqlive" or "iqiyi" or
                "qqmusic" or "thunder" or "netease-music" or "douyin" or "wps-office").ToArray();
            if (apps.Length == 0) throw new InvalidDataException();
            using var view = new LifeView();
            new LifeDesk(view, apps).Run();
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
        view.Login.Text = "核对登录入口";
        view.Undo.Visible = false;
        view.ExitPanel.Text = "原生关闭行为…";
        view.ExitPanel.Click += (_, _) =>
        {
            int i = Selected;
            if (i < 0 || layouts[i] is not { } card || busy) return;
            using var form = new LifeChoice(apps[i], card);
            form.ShowDialog(view);
        };
        view.Status.Text = "只读观察 · 仅匹配档案路径，不验证版本，不处理进程。";
        view.Apps.SelectedIndexChanged += (_, _) => Show();
        view.Pause.Click += (_, _) =>
        {
            int i = Selected;
            if (i < 0 || busy) return;
            paused[i] = !paused[i];
            history[i].Clear();
            tracks[i].Observe(0, null, 0, true);
            view.Apps.Items[i].SubItems[1].Text = paused[i] ? "—" : "重新核对";
            view.Apps.Items[i].SubItems[2].Text = paused[i] ? "已暂停观察" : "仅观察";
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
        view.Pause.Enabled = view.Login.Enabled = i >= 0 && !busy;
        view.ExitPanel.Enabled = i >= 0 && !busy && layouts[i] != null;
        view.RefreshNow.Enabled = !busy;
        if (i < 0) { view.Detail.Clear(); return; }
        view.Pause.Text = paused[i] ? "恢复观察" : "暂停观察";
        string text = $"{apps[i].Name} · 档案版本 {apps[i].ReviewedVersion} · 观察仅匹配档案路径，不验证版本。\r\n间隔采样可能漏掉短命进程；路径匹配不证明任务结束。\r\n" +
            (layouts[i] is { } card ? $"可管理关闭行为：{card.Route}\r\n" : "") +
            string.Join("\r\n", history[i].Reverse()) + "\r\n" + login[i];
        if (view.Detail.Text != text) view.Detail.Text = text;
    }

    private async Task Tick(int check = -1, bool refreshPaths = false)
    {
        if (busy || view.IsDisposed) return;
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
                return (info, groups, pulse.PlayerSeen, visible: groups.ToDictionary(x => x.Key, x => x.Value == null ? 0 : LifePulse.Visible(x.Value)));
            });
            if (view.IsDisposed) return;
            if (check >= 0) login[check] = batch.info!.ReplaceLineEndings("\r\n");
            long now = Environment.TickCount64;
            for (int i = 0; i < apps.Length; i++)
            {
                if (paused[i]) continue;
                string id = apps[i].Id;
                var group = batch.groups[id];
                string reason = tracks[i].Observe(now, group, batch.visible[id], false);
                bool player = batch.PlayerSeen.Contains(id);
                if (player) reason = "另见本地播放器路径；只观察，不能凭入口退出判定播放结束。" + reason;
                if (players != null && players.TryGetValue(id, out var path) && path == null)
                    reason = "本地播放器档案未核实，请刷新。" + reason;
                view.Apps.Items[i].SubItems[1].Text = player ? "另见本地播放器" :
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
                foreach (ListViewItem item in view.Apps.Items) item.SubItems[1].Text = "未知";
            }
        }
        finally { busy = false; if (!view.IsDisposed) Show(); }
    }
}

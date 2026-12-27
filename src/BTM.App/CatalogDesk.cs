using BTM.Core;
using System.Text.Json;

namespace BTM.App;

internal sealed class CatalogDesk : Form
{
    private readonly ListView list = new() { View = View.Details, FullRowSelect = true, HideSelection = false,
        MultiSelect = false, Dock = DockStyle.Fill, BorderStyle = BorderStyle.None };
    private readonly Label notes = new() { Dock = DockStyle.Bottom, Height = 95, Padding = new Padding(6), AutoEllipsis = true };
    private readonly Label status = new() { Dock = DockStyle.Bottom, Height = 56, Padding = new Padding(6) };
    private readonly FlowLayoutPanel commands = new() { Dock = DockStyle.Bottom, Height = 58, AutoSize = true };
    private readonly Button close = new() { Text = "请求关窗", AutoSize = true }, menu = new() { Text = "原生菜单退出", AutoSize = true },
        finish = new() { Text = "结束残留…", AutoSize = true }, check = new() { Text = "间隔复查", AutoSize = true };
    private readonly Button follow = new() { Text = "引导退出", AutoSize = true };
    private readonly Button launch = new() { Text = "跟踪启动", AutoSize = true };
    private CatalogRuntime.Launcher? launcher;
    private CatalogRuntime.HomeWitness? witness;
    private bool busy;
    private DeskRow? Selected => list.SelectedItems.Count == 1 ? list.SelectedItems[0].Tag as DeskRow : null;
    internal CatalogDesk()
    {
        Text = "见微 · 离线适配与现存后台";
        Font = new Font("Microsoft YaHei UI", 10); BackColor = Color.FromArgb(249, 248, 242);
        StartPosition = FormStartPosition.CenterScreen; ClientSize = new Size(865, 510); Padding = new Padding(18);
        list.Columns.Add("应用", 200); list.Columns.Add("文件版本", 158); list.Columns.Add("实例", 58); list.Columns.Add("本次观察", 370);
        list.BackColor = BackColor;
        var reload = new Button { Text = "刷新全部", AutoSize = true };
        commands.Controls.AddRange([reload, check, close, menu, follow, finish, launch]);
        Controls.AddRange([list, notes, commands, status]);
        list.SelectedIndexChanged += (_, _) => ShowDetails();
        reload.Click += async (_, _) => await Run(null);
        check.Click += async (_, _) => await Run(null, true);
        close.Click += async (_, _) => await Run(DeskAction.CloseWindow);
        menu.Click += async (_, _) => await Run(DeskAction.RequestExit);
        follow.Click += async (_, _) => await Run(null, manual: true);
        finish.Click += async (_, _) => await Run(Selected is { } row && launcher?.Ready(row) == true
            ? DeskAction.FinishLauncher : Selected?.TreeRoot != null ? DeskAction.FinishTreeRoot : DeskAction.FinishResidual);
        launch.Click += async (_, _) => await Run(null, start: true);
        FormClosed += (_, _) => { launcher?.Dispose(); witness?.Dispose(); };
        Shown += async (_, _) => await Run(null);
        FormClosing += (_, e) => { if (busy && e.CloseReason == CloseReason.UserClosing) e.Cancel = true; };
    }
    private void ShowDetails()
    {
        var row = Selected;
        check.Enabled = row?.Current == true;
        close.Enabled = row?.Window != null;
        menu.Enabled = row?.Current == true && row.Pins.Length > 0 && row.Profile.MenuExit.Length > 0;
        follow.Enabled = row?.Current == true && row.Pins.Length > 0;
        bool tracked = row != null && launcher?.Ready(row) == true;
        finish.Enabled = row?.CanFinish == true || tracked || row?.TreeRoot != null;
        finish.Text = tracked ? "结束启动器…" : row?.TreeRoot != null ? "收尾后台组…" : "结束残留…";
        launch.Visible = row?.Profile.TrackLauncher == true;
        launch.Enabled = row?.Current == true && row.Pins.Length == 0;
        notes.Text = row == null ? "只检查已适配路径；未知、共享或版本变化时保留。选择一行查看详情。" :
            (tracked ? "已核对本次启动器及已关闭的子窗口。仅在无任务时单独确认收尾。" : row.Profile.Guide) + "\n" + (row.ExternalNames > 0 ? $"另卷同名项已排除 {row.ExternalNames}  ·  " : "") + string.Join("  ·  ", row.Pins.GroupBy(p => Path.GetFileName(p.File)).Select(g => $"{g.Key} × {g.Count()}"));
    }
    private async Task Run(DeskAction? action, bool recheck = false, bool manual = false, bool start = false)
    {
        if (busy) return;
        var row = Selected;
        if ((action != null || recheck || manual || start) && row == null) return;
        busy = true; commands.Enabled = list.Enabled = false;
        try
        {
            string result = "仅按本次可核验范围显示。未见组件不保证以后不会重新出现。";
            if (start)
            {
                if (MessageBox.Show(this, $"启动 {row!.Profile.Name} 并在本窗口跟踪本次启动器？关闭见微即放弃跟踪，不自动结束程序。",
                    "跟踪启动", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                launcher?.Dispose(); launcher = null;
                launcher = await Task.Run(() => new CatalogRuntime.Launcher(row));
                status.Text = "正在等待应用启动…";
                await Task.Delay(10000);
                result = "仅本次启动受跟踪。使用后请刷新，再请求关窗。";
            }
            if (action != null)
            {
                var target = row!;
                var approval = new DeskApproval(target.Profile, target.Root!, action.Value, target.Pins);
                var detail = action switch
                {
                    DeskAction.FinishTreeRoot => $"已识别 {target.Pins.Length} 个后台实例。请先从托盘正常退出，确认无待保存、上传或同步任务。仅强制结束根组件 {Path.GetFileName(target.TreeRoot!.File)}（实例 {target.TreeRoot.Id}），可能中断云服务并丢失数据。其余组件只观察。",
                    DeskAction.FinishLauncher => $"将强制结束本次启动器（实例 {target.Pins.Single().Id}）。无法撤销，可能中断任务。",
                    DeskAction.FinishResidual => $"将强制结束 {target.Profile.Residual}（实例 {target.Pins.Single().Id}）。无法撤销，可能中断同步或丢失数据。",
                    DeskAction.RequestExit => $"确认后 18 秒内请手动展开此应用的托盘菜单或主菜单。见微将尝试调用「{target.Profile.MenuExit}」，不代答退出提示。",
                    _ => "仅请求关闭主窗口，可能转入托盘。请自行处理原生提示。"
                };
                if (MessageBox.Show(this, $"{target.Profile.Name} · {target.Profile.Version}\n{detail}\n\n程序不能自动确认所有任务。确认没有编辑、会议、传输或同步，仅授权本次操作？",
                    "核对现有实例", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                status.Text = action == DeskAction.RequestExit ? "请展开目标应用原生菜单，不要重复点击。" : "正在复核实例…";
                result = await Task.Run(() => CatalogRuntime.Execute(target, action.Value, approval, launcher));
            }
            if (manual)
            {
                status.Text = "请在 35 秒内按上方说明自行退出，见微只观察并复查，不操作应用。";
                result = await Task.Run(() => CatalogRuntime.FollowManualExit(row!));
            }
            if (recheck) result = await Task.Run(() => CatalogRuntime.Recheck(row!));
            status.Text = "正在核验知识包、安装身份和现存实例…";
            var entries = await Task.Run(CatalogRuntime.Scan);
            list.Items.Clear();
            foreach (var entry in entries)
            {
                var e = entry;
                if (witness?.Id == entry.Profile.Id)
                {
                    if (witness.Select(entry) != null)
                        e = entry with { Witness = witness, State = witness.Document ? "已核对文档退出，检查后台组" : "已核对首页退出，检查后台组" };
                    else { witness.Dispose(); witness = null; }
                }
                if (witness == null && entry.Profile.Tree != null)
                {
                    witness = await Task.Run(() => CatalogRuntime.HomeWitness.Capture(entry));
                    if (witness != null) e = entry with { State = witness.Document ? "已识别文档，请保存退出后刷新" : "已识别首页，请正常退出后刷新" };
                }
                launcher?.Observe(e);
                var item = new ListViewItem(new[] { e.Profile.Name, e.Profile.Version, e.Verified ? e.Pins.Length.ToString() : "—", e.State }) { Tag = e };
                list.Items.Add(item);
                if (e.Profile.Id == row?.Profile.Id) item.Selected = true;
            }
            status.Text = result;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            launcher?.Dispose(); launcher = null;
            witness?.Dispose(); witness = null;
            list.Items.Clear();
            status.Text = "未确认：请核对离线包或实际窗口与进程，刷新后再判断。不要重复派发。";
        }
        finally { busy = false; commands.Enabled = list.Enabled = true; ShowDetails(); }
    }
    internal static int Report()
    {
        using var output = new StreamWriter(Console.OpenStandardOutput());
        try
        {
            var rows = CatalogRuntime.Scan();
            output.WriteLine(JsonSerializer.Serialize(rows.Select(r => new { r.Profile.Id, r.Verified, r.Current,
                r.State, r.ExternalNames, Count = r.Verified ? r.Pins.Length : (int?)null, r.CanFinish, TreeCandidate = r.TreeRoot != null, ActionAuthorized = false })));
            return rows.All(r => r.Current) ? 0 : 1;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { output.WriteLine("{\"state\":\"unavailable\"}"); return 2; }
    }
}

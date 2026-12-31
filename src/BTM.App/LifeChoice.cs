using BTM.Core;

namespace BTM.App;

internal sealed class LifeChoice : Form
{
    private readonly OfflineProfile profile;
    private readonly LifeCard card;
    private readonly TextBox note = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill };
    private readonly Button read = new() { Text = "读取当前值", AutoSize = true };
    private readonly Button save = new() { Text = "预览并保存", AutoSize = true, Enabled = false };
    private readonly Button undo = new() { Text = "恢复原设置", AutoSize = true, Enabled = false };
    private PreferencePreview? current;
    private bool busy;
    internal LifeChoice(OfflineProfile app, LifeCard layout)
    {
        profile = app;
        card = layout;
        Text = card.Title + " · " + app.Name;
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Microsoft YaHei UI", 10);
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(550, 310);
        var flow = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true };
        flow.Controls.AddRange([read, save, undo]);
        Controls.Add(note);
        Controls.Add(flow);
        Report("请先打开：" + card.Route + "。\r\n每次操作后请在 30 秒内切回该页，保持原布局，鼠标移开选项。仅支持受审版本和 144 DPI。保存后持续生效，撤销需再打开本页。不会结束进程。\r\n");
        if (card.Confirm != null) Report("请从未修改的基本设置页开始。见微只选中选项，不代点确定。选中后等待两秒，检查无其他改动，再点原生确定并重新打开基本设置页供回读。点设置窗 × 会放弃选择。");
        if (card.Login) Report("只关闭已开启的开机启动，同时核对当前用户 Run 登记。恢复会重新开启。系统审批或登记不符时停止；不会直接改注册表。");
        if (card.Links) Report("只关闭迅雷的剪切板下载链接识别，不改浏览器接管。见微不读取剪贴板；恢复会重新开启迅雷的识别功能。");
        try
        {
            if (PreferenceStore.Load(card.Slot) != null) Report("已有恢复记录，请先读取当前值。");
        }
        catch (Exception e) when (e is not OutOfMemoryException) { Report("恢复记录无法核实，不可写入。"); }
        read.Click += (_, _) => Run("read");
        save.Click += (_, _) => Run("save");
        undo.Click += (_, _) => Run("undo");
        FormClosing += (_, e) => { if (busy && e.CloseReason == CloseReason.UserClosing) e.Cancel = true; };
    }
    private void Report(string text) => note.AppendText(text + "\r\n");
    private string Label(string value) => card.Login ? (value == "on" ? "开机启动开启" : "开机启动关闭") : value switch { "tray" => "最小化到托盘", "exit" => "退出程序", "on" => "识别开启", "off" => "识别关闭", _ => "未知" };
    private async void Run(string op)
    {
        if (busy) return;
        var preview = current;
        busy = true;
        read.Enabled = save.Enabled = undo.Enabled = false;
        try
        {
            if (op != "read")
            {
                if (preview == null) return;
                string next = op == "save" ? preview.Next : preview.Pending!.Original;
                string message = preview.Current == next ? "已是原值，只结清本次恢复记录。" :
                    $"{Label(preview.Current)} → {Label(next)}。将移动鼠标并点击原生选项。";
                if (card.Confirm != null && preview.Current != next)
                    message += "\n选中后等待两秒。请确认没有其他改动，再亲自点击软件的确定并重新打开基本设置页。总限时 90 秒。";
                if (MessageBox.Show(this, profile.Name + "：" + message + "\n确认后请切回设置页。", "确认" + card.Title, MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) { Report("已取消，未写入。"); return; }
            }
            current = null;
            Report("请切回目标软件设置页，等待核对完成。");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(card.Confirm != null && op != "read" ? 90 : 30));
            current = await Task.Run(() =>
            {
                using var lease = new Mutex(false, CatalogKeep.Lease, out bool first);
                if (!first) throw new InvalidOperationException();
                var token = timeout.Token;
                var session = new PreferenceSession(new LifePreference(profile, card, token));
                while (true)
                {
                    token.ThrowIfCancellationRequested();
                    nint h = PreferenceSurface.Foreground();
                    if (h != 0 && PreferenceSurface.GetWindowThreadProcessId(h, out int pid) != 0 && pid != Environment.ProcessId &&
                        PreferenceSurface.Class(h) == card.Class)
                    {
                        Thread.Sleep(650);
                        if (h == PreferenceSurface.Foreground()) break;
                    }
                    Thread.Sleep(120);
                }
                return op switch
                {
                    "read" => session.Read(), "save" => session.Save(preview!, token),
                    "undo" => session.Restore(preview!), _ => throw new InvalidOperationException()
                };
            });
            if (IsDisposed) return;
            Report((op == "read" ? "已读" : op == "save" ? "保存后回读" : "恢复后回读") + "：" + Label(current.Current));
            if (current.State == "conflict") Report("记录与当前环境冲突，已保留。");
            else if (current.Pending != null) Report("可恢复至：" + Label(current.Pending.Original));
            Report(card.Login ? "原生开关与当前用户 Run 登记一致，未验证登录时实际启动。" : card.Links ? "已核对开关，未验证实际链接唤起。" : "界面回读不等于重启后生效，请核对实际关闭行为。");
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            current = null;
            if (!IsDisposed && card.Confirm != null) Report("未核实保存。若设置页仍有未提交的改动，请先自行处理，再重新打开基本设置页核对记录。");
            else if (!IsDisposed) Report("未确认结果。请核对设置页、布局和窗口遮挡；若有记录，请重读后恢复，不要重复写入。");
        }
        finally
        {
            busy = false;
            if (!IsDisposed)
            {
                read.Enabled = true;
                save.Enabled = current is { CanApply: true };
                undo.Enabled = current?.State is "changed" or "original";
            }
        }
    }
}

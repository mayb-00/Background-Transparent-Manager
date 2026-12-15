using BTM.Core;
using System.Drawing.Drawing2D;

namespace BTM.App;

internal sealed class MainForm : Form
{
    private static readonly Color Ink = Color.FromArgb(22, 45, 59), Muted = Color.FromArgb(76, 97, 112),
        Teal = Color.FromArgb(0, 110, 95), Paper = Color.FromArgb(244, 247, 249), RuleLine = Color.FromArgb(222, 231, 235),
        Amber = Color.FromArgb(155, 80, 10), Navy = Color.FromArgb(12, 51, 65), Mint = Color.FromArgb(94, 234, 197);
    private readonly bool example;
    private readonly Button manage = new(), launch = new();
    private readonly CancellationTokenSource lifetime = new();
    private bool observing;
    private int scanSequence;
    private string sessionNote = "";
    private bool managing;
    private readonly Sandbox sandbox = new();
    private readonly Button refresh = new(), startupTab = new(), processTab = new(), notesTab = new(), identity = new();
    private readonly Panel list = new() { AutoScroll = true, BackColor = Color.White };
    private readonly Label title = new(), heading = new(), subtitle = new(), count = new(), countLabel = new(),
        running = new(), runningLabel = new(), footer = new(), status = new(), empty = new();
    private readonly PictureBox logo = new() { SizeMode = PictureBoxSizeMode.Zoom };
    private readonly Panel summary = new() { BackColor = Navy };
    private readonly List<Font> fonts = [];
    private AppSnapshot? snapshot;
    private int tab;
    private bool ready;
    private int Px(int n) => (int)Math.Round(n * DeviceDpi / 96.0);
    private Button[] Tabs => [startupTab, processTab, notesTab];
    private Font NewFont(int size, bool bold = false)
    {
        var f = new Font("Microsoft YaHei UI", size * 0.75f, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Point);
        fonts.Add(f); return f;
    }
    private void LabelStyle(Label l, int size, Color color, bool bold = false)
    {
        l.Font = NewFont(size, bold); l.ForeColor = color; l.AutoEllipsis = true; l.TextAlign = ContentAlignment.MiddleLeft;
    }
    private void ButtonStyle(Button b, string text, Color bg, Color fg)
    {
        b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderSize = 0; b.UseVisualStyleBackColor = false;
        b.Text = text; b.Font = NewFont(14, true); b.ForeColor = fg; b.BackColor = bg; b.Cursor = Cursors.Hand; b.UseMnemonic = false;
    }
    public MainForm(bool example)
    {
        this.example = example;
        Text = "后台透明管家  ·  " + (!example && LabProfile.Current?.Host != null ? "H3.1 本机按需运行" : "M3 按需运行实验版") + (example ? "（模拟）" : "");
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Paper; ForeColor = Ink; DoubleBuffered = true; StartPosition = FormStartPosition.CenterScreen;
        Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        logo.Image = Icon?.ToBitmap();
        LabelStyle(title, 21, Ink, true); title.Text = "后台透明管家";
        LabelStyle(status, 13, Muted); status.Text = example ? "模拟数据  /  不读取本机" : "本机检查  /  只读";
        ButtonStyle(launch, "启动应用", Teal, Color.White); launch.Visible = false;
        launch.Click += async (_, _) => await StartSession();
        FormClosing += (_, _) => lifetime.Cancel();
        ButtonStyle(manage, "查看方案", Navy, Color.White); manage.Enabled = false;
        manage.Click += async (_, _) => await Manage();
        ButtonStyle(refresh, "重新检查", Teal, Color.White); refresh.Click += async (_, _) => await RefreshData();
        ButtonStyle(identity, "", Navy, Mint); identity.TextAlign = ContentAlignment.MiddleLeft;
        identity.FlatAppearance.MouseOverBackColor = Color.FromArgb(20, 71, 82);
        identity.Click += (_, _) => ShowIdentity();
        LabelStyle(heading, 24, Color.White, true); LabelStyle(subtitle, 13, Color.FromArgb(199, 221, 227));
        LabelStyle(count, 27, Mint, true); LabelStyle(countLabel, 13, Color.White);
        LabelStyle(running, 27, Color.White, true); LabelStyle(runningLabel, 13, Color.White);
        countLabel.Text = "已启用自启入口"; runningLabel.Text = "进程 / 服务运行中";
        LabelStyle(footer, 13, Muted); LabelStyle(empty, 14, Muted); empty.TextAlign = ContentAlignment.MiddleCenter;
        summary.Controls.AddRange([identity, heading, subtitle, count, countLabel, running, runningLabel]);
        for (int i = 0; i < Tabs.Length; i++)
        {
            int index = i;
            var b = Tabs[i]; ButtonStyle(b, "", Paper, Muted); b.Click += (_, _) => { tab = index; RenderList(); };
        }
        Controls.AddRange([logo, title, status, refresh, manage, launch, summary, startupTab, processTab, notesTab, list, footer]);
        Shown += async (_, _) => await RefreshData();
        ready = true;
        MinimumSize = SizeFromClientSize(new Size(Px(700), Px(455)));
        ClientSize = new Size(Px(856), Px(600));
        PerformLayout();
    }
    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (!ready) return;
        int w = ClientSize.Width, margin = Px(25), inner = w - margin * 2;
        logo.SetBounds(margin, Px(21), Px(32), Px(32));
        title.SetBounds(margin + Px(43), Px(13), Px(152), Px(46));
        status.SetBounds(margin + Px(202), Px(18), Px(205), Px(40));
        manage.SetBounds(w - margin - Px(110), Px(18), Px(110), Px(37));
        refresh.SetBounds(w - margin - Px(230), Px(18), Px(110), Px(37));
        summary.SetBounds(margin, Px(73), inner, Px(140));
        identity.SetBounds(Px(18), Px(12), inner - Px(310), Px(30));
        heading.SetBounds(Px(22), Px(41), inner - Px(305), Px(42));
        subtitle.SetBounds(Px(22), Px(82), inner - Px(305), Px(46));
        count.SetBounds(inner - Px(260), Px(37), Px(110), Px(44));
        countLabel.SetBounds(count.Left, Px(81), Px(115), Px(24));
        running.SetBounds(inner - Px(136), count.Top, Px(130), count.Height);
        runningLabel.SetBounds(running.Left, countLabel.Top, Px(132), countLabel.Height);
        for (int i = 0; i < Tabs.Length; i++) Tabs[i].SetBounds(margin + Px(132 * i), Px(229), Px(132), Px(40));
        launch.SetBounds(w - margin - Px(142), Px(228), Px(142), Px(37));
        list.SetBounds(margin, Px(269), inner, Math.Max(Px(80), ClientSize.Height - Px(319)));
        footer.SetBounds(margin, list.Bottom + Px(6), inner, Px(35));
        LayoutRows();
    }
    private void LayoutRows()
    {
        int y = list.AutoScrollPosition.Y;
        foreach (Control child in list.Controls)
        {
            int h = child == empty ? list.ClientSize.Height : Px(69);
            child.SetBounds(0, y, list.ClientSize.Width, h); y += h;
        }
    }
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData != Keys.F5) return base.ProcessCmdKey(ref msg, keyData);
        if (refresh.Enabled) refresh.PerformClick(); return true;
    }
    private async Task StartSession()
    {
        if (observing || managing || example || snapshot == null || LabProfile.Current is not { CanManage: true } profile) return;
        var helper = ManagedSession.Candidate(profile, snapshot) ? snapshot.Processes[0] : null;
        var prior = helper == null ? "" : $"启动前：将核对并结束原计划任务留下的 {helper.File}（PID {helper.Pid}）。身份不符则取消。\n\n";
        if (MessageBox.Show(this, prior + $"以普通权限启动{profile.Rule.DisplayName}，本次会话请保持管家打开。\n\n主程序和托盘正常结束后，管家将尝试关闭本次启动的桌宠与守护组件。无窗口或无响应时可能强制结束已核验的残留进程。更新、重开或归属不明时跳过。\n\n本地记录会话时间、退出码和清理结果。是否同意？", "按需运行", MessageBoxButtons.YesNo, MessageBoxIcon.Information, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        observing = true; launch.Enabled = manage.Enabled = false;
        var progress = new Progress<string>(text =>
        {
            if (!observing || IsDisposed) return;
            footer.Text = sessionNote = text;
            if (refresh.Enabled) refresh.PerformClick();
        });
        var token = lifetime.Token;
        var session = new ManagedSession(profile);
        Task<bool> ConfirmExit() => InvokeAsync(() => MessageBox.Show(this,
            $"刚才是你从托盘退出了{profile.Rule.DisplayName}吗？\n\n主程序返回了非零退出码。若是闪退、自动重启或不确定，请选“否”。选“是”后将重新核验并尝试关闭本次启动的后台残留。",
            "确认本次退出", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes, token);
        try { sessionNote = await Task.Run(() => session.Run(progress, token, helper, ConfirmExit), token); }
        catch (OperationCanceledException) { session.Trace("cancelled"); sessionNote = "会话观察已停止。"; }
        catch (Exception ex) { session.Trace("paused " + ex.GetType().Name); sessionNote = "本次观察暂停：" + ex.Message; }
        finally
        {
            observing = false;
            if (!IsDisposed && !token.IsCancellationRequested) await RefreshData();
        }
    }
    private async Task Manage()
    {
        if (snapshot == null || managing) return;
        if (example)
        {
            var message = sandbox.Managed ? "按备份恢复模拟任务和服务的初始设置。" : string.Join("\n", sandbox.Preview().Changes.Select(Policy.Describe));
            if (MessageBox.Show(this, message + "\n\n仅修改内存中的虚构示例。已运行的组件保持运行，关闭后丢弃模拟状态。", "模拟操作", MessageBoxButtons.OKCancel, MessageBoxIcon.Information) == DialogResult.OK)
            {
                sandbox.Toggle(); await RefreshData();
            }
            return;
        }
        if (manage.Text == "查看方案") { Details("启动管理 · 只读", ManagementDialog.Preview(snapshot)); return; }
        if (manage.Text == "开启管理" && Policy.Block(snapshot) is string reason)
        {
            MessageBox.Show(this, reason + "\n\n处理后请点击「重新检查」。", "暂不接管", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        managing = true; manage.Enabled = refresh.Enabled = launch.Enabled = false;
        sessionNote = "";
        try { await ManagementDialog.OpenAsync(manage.Text != "开启管理"); }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223) { MessageBox.Show(this, "已取消授权，未执行操作。"); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "授权未完成"); }
        finally { managing = false; if (!IsDisposed) await RefreshData(); }
    }
    private async Task RefreshData()
    {
        var request = ++scanSequence;
        manage.Enabled = launch.Enabled = false;
        refresh.Enabled = false; refresh.Text = "检查中…"; identity.Enabled = false;
        foreach (var b in Tabs) b.Enabled = false;
        footer.Text = "正在核验本地安装记录、启动入口和进程…";
        if (snapshot == null) { heading.Text = "正在读取本机状态"; count.Text = running.Text = "—"; }
        try
        {
            var scan = await Task.Run(() => Program.Load(example));
            if (IsDisposed || request != scanSequence) return;
            if (example) scan = sandbox.Render(scan);
            snapshot = scan;
            (status.Text, manage.Text) = example ? (sandbox.Managed ? ("模拟 · 已设置", "解除管理") : ("模拟 · 未管理", "开启管理")) : ManagementDialog.State(scan);
            var profile = example ? null : LabProfile.Current;
            launch.Visible = profile is { CanManage: true } && manage.Text == "解除管理";
            launch.Text = observing ? "正在观察" : "启动" + scan.Name;
            launch.Enabled = !observing && profile != null && (scan.Processes.Length == 0 || ManagedSession.Candidate(profile, scan)) &&
                SessionPolicy.Block(scan, true) == null && profile.Eligible(scan);
            manage.Enabled = !observing && (!launch.Visible || scan.Warnings.Length == 0);
            identity.Enabled = true; identity.Text = $"{scan.Name}   {scan.Install.Version}    ·    安装详情  ›";
            heading.Text = scan.Heading; subtitle.Text = scan.Summary;
            count.Text = scan.Install.State == Installation.NotFound ? "—" : $"{scan.Enabled} 项";
            countLabel.Text = scan.Uncertain > 0 ? $"启用 · {scan.Uncertain} 待核验" : "已启用自启入口";
            running.Text = scan.Activity is Activity.Uncertain or Activity.NotInstalled ? "—" : $"{scan.Processes.Length} / {scan.ServicesRunning}";
            footer.Text = $"{scan.Time:HH:mm:ss}  已检查    ·    " + (scan.Example ? "仅演示界面，不是本机状态" :
                profile?.Host != null ? "本机实验版 · 关闭窗口不会撤销启动限制。" :
                scan.Install.State == Installation.Verified && !scan.Tested ? "此版本尚未完整验证，仅展示所见事实。" : "仅检查已知组件，不更改任何设置。") + "    ·    选择一行查看详情";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (IsDisposed || request != scanSequence) return;
            snapshot = null; manage.Enabled = false; status.Text = "未确认"; identity.Text = ""; heading.Text = "无法完成检查";
            subtitle.Text = "未获得可靠结果，不代表应用未安装。"; count.Text = running.Text = "—";
            footer.Text = "请检查本地规则文件后按 F5 重试。";
            empty.Text = ex is IOException ? ex.Message : "无法读取或解析规则及系统状态：" + ex.GetType().Name;
        }
        finally
        {
            if (!IsDisposed && request == scanSequence)
            {
                if (snapshot?.Warnings.FirstOrDefault() is string warning) footer.Text = warning;
                else if (snapshot != null && sessionNote != "") footer.Text = sessionNote;
                refresh.Enabled = true; refresh.Text = "重新检查"; foreach (var b in Tabs) b.Enabled = true; RenderList();
            }
        }
    }
    private void ShowIdentity()
    {
        if (snapshot is not { } s) return;
        Details(s.Name + " · 安装详情", $"{s.Install.Note}\n\n版本：{s.Install.Version ?? "无法确认"}\n安装位置：{s.Install.Root ?? "无法确认"}\n\n本次扫描仅读取规则指定的本地信息。启动配置不代表实际启动历史。进程数和运行中的服务数分别展示，不将服务宿主的其他服务算入应用。");
    }
    private void Details(string caption, string details)
    {
        using var dialog = new Form
        {
            Text = caption,
            ShowInTaskbar = false,
            StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(Px(590), Px(275)),
            MinimizeBox = false,
            MaximizeBox = false,
            BackColor = Color.White,
            Padding = new Padding(Px(22))
        };
        var close = new Button { Text = "关闭", Dock = DockStyle.Bottom, Height = Px(36), DialogResult = DialogResult.OK, Font = footer.Font };
        dialog.Controls.Add(new TextBox
        {
            Multiline = true,
            Dock = DockStyle.Fill,
            ReadOnly = true,
            BorderStyle = BorderStyle.None,
            Text = details.ReplaceLineEndings(Environment.NewLine),
            ScrollBars = ScrollBars.Vertical,
            BackColor = Color.White,
            ForeColor = Ink,
            Font = footer.Font
        });
        dialog.Controls.Add(close); dialog.AcceptButton = dialog.CancelButton = close; dialog.Shown += (_, _) => close.Focus(); dialog.ShowDialog(this);
    }
    private void RenderList()
    {
        list.SuspendLayout();
        foreach (var child in list.Controls.Cast<Control>().ToArray()) { list.Controls.Remove(child); if (child != empty) child.Dispose(); }
        list.AutoScrollPosition = Point.Empty;
        startupTab.Text = $"入口检查   {snapshot?.Entries.Length}";
        processTab.Text = $"运行组件   {snapshot?.Processes.Length + snapshot?.ServicesRunning}";
        notesTab.Text = $"核验提示   {snapshot?.Warnings.Length + snapshot?.Uncertain}";
        for (int i = 0; i < Tabs.Length; i++)
        {
            Tabs[i].BackColor = tab == i ? Color.White : Paper; Tabs[i].ForeColor = tab == i ? Teal : Muted;
        }
        if (snapshot is { } s)
        {
            empty.Text = tab switch { 0 => "没有可展示的入口", 1 => "未发现可确认归属的运行组件", _ => "本次未发现入口冲突或读取限制" };
            if (tab is 0 or 2) foreach (var entry in s.Entries)
            {
                if (tab == 2 && entry.Status is not (Startup.Unknown or Startup.Mismatch)) continue;
                var (badge, tone) = entry.Status switch
                {
                    Startup.Enabled => ("已启用", Teal),
                    Startup.Disabled => ("已禁用", Muted),
                    Startup.Manual => ("手动", Muted),
                    Startup.Missing => ("未发现", Muted),
                    Startup.Mismatch => ("归属不符", Amber),
                    _ => ("未确认", Amber)
                };
                var hint = entry.Kind == "登录启动" && entry.Status == Startup.Enabled ? "用户登录时可启动应用" : entry.Details.Split('\n')[0];
                AddRow(entry.Kind, entry.Label, hint, badge, tone, $"{entry.Kind}  ·  {badge}\n{entry.Name}\n\n{entry.Details}");
            }
            if (tab == 1)
            {
                foreach (var proc in s.Processes)
                    AddRow("进程", proc.Label, proc.File, "PID " + proc.Pid, Teal, $"{proc.File}  ·  PID {proc.Pid}\n\n{proc.Path}");
                foreach (var service in s.Entries.Where(e => e.Running == true))
                    AddRow(service.Kind, service.Label, service.Name, "运行中", Teal, service.Name + "\n\n" + service.Details);
            }
            if (tab == 2) foreach (var note in s.Warnings) AddRow("提示", "读取或归属受限", note, "未计入", Amber, note);
        }
        if (list.Controls.Count == 0) list.Controls.Add(empty);
        LayoutRows(); list.ResumeLayout(true); LayoutRows();
    }
    private void AddRow(string kind, string label, string hint, string badge, Color tone, string detail)
    {
        var row = new Row(kind, label, hint, badge, tone, heading: refresh.Font, body: footer.Font);
        row.Click += (_, _) => Details(label, detail); list.Controls.Add(row);
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing) { logo.Image?.Dispose(); empty.Dispose(); foreach (var font in fonts) font.Dispose(); }
        base.Dispose(disposing);
    }
    private sealed class Row : Button
    {
        private readonly string kind, label, hint, badge;
        private readonly Color tone;
        private readonly Font heading;
        public Row(string kind, string label, string hint, string badge, Color tone, Font heading, Font body)
        {
            this.kind = kind; this.label = label; this.hint = hint; this.badge = badge; this.tone = tone; this.heading = heading;
            Font = body; Cursor = Cursors.Hand; TabStop = true; FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0;
            AccessibleName = $"{kind}，{label}，{hint}，{badge}，详情"; DoubleBuffered = true;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            int D(int n) => (int)Math.Round(n * DeviceDpi / 96.0);
            g.Clear(ClientRectangle.Contains(PointToClient(MousePosition)) || Focused ? Color.FromArgb(238, 247, 247) : Color.White);
            void Draw(string t, Font f, Color c, int x, int y, int w, int h) => TextRenderer.DrawText(g, t, f, new Rectangle(x, D(y), w, D(h)), c,
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            Draw(kind, Font, Muted, D(19), 0, D(82), 68);
            Draw(label, heading, Ink, D(109), 10, Width - D(255), 24);
            Draw(hint, Font, Muted, D(109), 34, Width - D(255), 22);
            Draw(badge, heading, tone, Width - D(130), 0, D(100), 68);
            using var line = new Pen(RuleLine); g.DrawLine(line, D(20), Height - 1, Width - D(20), Height - 1);
            using var arrow = new Pen(Muted, D(2)); g.SmoothingMode = SmoothingMode.AntiAlias;
            g.DrawLines(arrow, new Point[] { new(Width - D(27), D(30)), new(Width - D(22), D(35)), new(Width - D(27), D(40)) });
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, ClientRectangle);
        }
    }
}

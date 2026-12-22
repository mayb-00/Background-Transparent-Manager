using BTM.Core;
using System.Drawing.Drawing2D;

namespace BTM.App;

internal sealed partial class MainForm : Form
{
    private static readonly Color
        PureWhite = Color.FromArgb(255, 255, 255),
        SurfaceSubtle = Color.FromArgb(249, 250, 251),
        HoverSurface = Color.FromArgb(248, 250, 252),
        Ink = Color.FromArgb(17, 24, 39),
        Muted = Color.FromArgb(107, 114, 128),
        Border = Color.FromArgb(229, 231, 235),
        RuleLine = Color.FromArgb(241, 245, 249),
        Accent = Color.FromArgb(13, 148, 136),
        AccentSoft = Color.FromArgb(236, 253, 245),
        AccentInk = Color.FromArgb(15, 118, 110),
        PrimaryDark = Color.FromArgb(15, 23, 42),
        Amber = Color.FromArgb(180, 83, 9),
        AmberSoft = Color.FromArgb(254, 243, 199),
        NeutralSoft = Color.FromArgb(243, 244, 246);

    private readonly bool example, hasShortcutUI;
    private readonly Button manage = new(), launch = new(), shortcut = new(), resetLaunch = new(), center = new();
    private StudyCenter? workspace;
    private ObservationLifetime lifetime = new();
    private bool observing, closeAfterObservation;
    private int scanSequence;
    private string sessionNote = "";
    private bool managing, editingShortcut;
    private readonly Sandbox sandbox = new();
    private readonly Button refresh = new(), startupTab = new(), processTab = new(), notesTab = new(), identity = new();
    private readonly Panel sidebar = new() { BackColor = PureWhite };
    private readonly Panel divider = new() { BackColor = Border };
    private readonly Panel appCard = new() { BackColor = SurfaceSubtle };
    private readonly Panel countCard = new() { BackColor = SurfaceSubtle };
    private readonly Panel runningCard = new() { BackColor = SurfaceSubtle };
    private readonly Panel tabBar = new() { BackColor = PureWhite };
    private readonly Panel tabLine = new() { BackColor = Border };
    private readonly Panel tabIndicator = new() { BackColor = Accent };
    private readonly Panel list = new() { AutoScroll = true, BackColor = PureWhite };
    private readonly Label title = new(), heading = new(), subtitle = new(), count = new(), countLabel = new(),
        running = new(), runningLabel = new(), footer = new(), status = new(), empty = new();
    private readonly PictureBox logo = new() { SizeMode = PictureBoxSizeMode.Zoom };
    private readonly List<Font> fonts = [];
    private AppSnapshot? snapshot;
    private int tab;
    private bool ready;

    private int Px(int n) => (int)Math.Round(n * DeviceDpi / 96.0);
    private Button[] Tabs => [overviewTab, startupTab, processTab, notesTab, recentTab];

    private Font NewFont(int size, bool bold = false)
    {
        var f = new Font("Microsoft YaHei UI", size * 0.75f, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Point);
        fonts.Add(f);
        return f;
    }

    private void LabelStyle(Label l, int size, Color color, bool bold = false)
    {
        l.Font = NewFont(size, bold);
        l.ForeColor = color;
        l.AutoEllipsis = true;
        l.TextAlign = ContentAlignment.MiddleLeft;
    }

    private void ButtonStyle(Button b, string text, Color bg, Color fg, int fontSize = 13, bool bold = true)
    {
        b.FlatStyle = FlatStyle.Flat;
        b.FlatAppearance.BorderSize = 0;
        b.UseVisualStyleBackColor = false;
        b.Text = text;
        b.Font = NewFont(fontSize, bold);
        b.ForeColor = fg;
        b.BackColor = bg;
        b.Cursor = Cursors.Hand;
        b.UseMnemonic = false;
    }

    private static void PaintCardBorder(object? sender, PaintEventArgs e)
    {
        if (sender is not Control c) return;
        using var pen = new Pen(Border);
        e.Graphics.DrawRectangle(pen, 0, 0, c.Width - 1, c.Height - 1);
    }

    private Rule? selected;
    private readonly bool canChoose;

    internal void ShowHistory() { tab = 4; if (snapshot != null) RenderList(); }

    public MainForm(bool example) : this(example, null) { }

    internal MainForm(bool example, Rule? selection)
    {
        canChoose = !example && LabProfile.Current == null;
        if (!canChoose && selection != null) throw new InvalidOperationException("当前模式不支持外部规则。");
        selected = selection;
        this.example = example;
        Text = $"后台透明管家 {Application.ProductVersion.Split('+')[0]}  ·  " + (example ? "演示模式" : LabProfile.Current?.Host != null ? "本机按需运行" : "本地检查");
        AutoScaleMode = AutoScaleMode.None;
        BackColor = PureWhite;
        ForeColor = Ink;
        DoubleBuffered = true;
        StartPosition = FormStartPosition.CenterScreen;
        Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        logo.Image = Icon?.ToBitmap();

        LabelStyle(title, 18, Ink, true);
        title.Text = "后台透明管家";

        LabelStyle(status, 12, Muted);
        status.Text = example ? "模拟数据 · 不读取本机" : "本机检查 · 只读";

        ButtonStyle(identity, "", SurfaceSubtle, AccentInk, 12, true);
        identity.TextAlign = ContentAlignment.MiddleLeft;
        identity.FlatAppearance.MouseOverBackColor = NeutralSoft;
        identity.Click += (_, _) => ShowIdentity();

        LabelStyle(heading, 18, Ink, true);
        LabelStyle(subtitle, 12, Muted);
        subtitle.TextAlign = ContentAlignment.TopLeft;

        LabelStyle(count, 22, AccentInk, true);
        LabelStyle(countLabel, 12, Muted);
        countLabel.Text = "已启用的自启动项";

        LabelStyle(running, 22, Ink, true);
        LabelStyle(runningLabel, 12, Muted);
        runningLabel.Text = "进程 / 服务";

        appCard.Paint += PaintCardBorder;
        countCard.Paint += PaintCardBorder;
        runningCard.Paint += PaintCardBorder;

        appCard.Controls.AddRange([identity, heading, subtitle]);
        countCard.Controls.AddRange([count, countLabel]);
        runningCard.Controls.AddRange([running, runningLabel]);

        ButtonStyle(launch, "启动应用", Accent, PureWhite, 13, true);
        launch.FlatAppearance.MouseOverBackColor = AccentInk;
        launch.AccessibleDescription = "启动受管应用，使用期间可停止本窗口的观察，不会退出应用。";
        launch.Visible = false;
        launch.Click += async (_, _) =>
        {
            if (!observing) { await StartSession(); return; }
            launch.Enabled = false;
            footer.Text = "正在停止观察，不会退出应用…";
            lifetime.Cancel(StopSource.MainWindow);
        };

        ButtonStyle(manage, "查看方案", PrimaryDark, PureWhite, 13, true);
        manage.FlatAppearance.MouseOverBackColor = Color.FromArgb(30, 41, 59);
        manage.Enabled = false;
        manage.Click += async (_, _) => await Manage();

        ButtonStyle(refresh, "重新检查", PureWhite, Ink, 13, true);
        refresh.FlatAppearance.BorderSize = 1;
        refresh.FlatAppearance.BorderColor = Color.FromArgb(209, 213, 219);
        refresh.FlatAppearance.MouseOverBackColor = SurfaceSubtle;
        refresh.Click += async (_, _) => await RefreshData();

        ButtonStyle(shortcut, "快捷方式…", PureWhite, Ink, 13, true);
        shortcut.AccessibleName = "管理受管桌面快捷方式";
        shortcut.FlatAppearance.BorderSize = 1;
        shortcut.FlatAppearance.BorderColor = Color.FromArgb(209, 213, 219);
        shortcut.FlatAppearance.MouseOverBackColor = SurfaceSubtle;
        hasShortcutUI = !example && LabProfile.Current is { CanManage: true, LaunchId: not null };
        shortcut.Visible = hasShortcutUI || canChoose;
        if (canChoose)
        {
            shortcut.Text = "切换应用…";
            shortcut.AccessibleName = "打开另一份只读规则";
            shortcut.Click += async (_, _) =>
            {
                if (!refresh.Enabled || editingShortcut) return;
                editingShortcut = true;
                try
                {
                    if (RulePicker.Choose(this) is not { } rule) return;
                    selected = rule;
                    snapshot = null;
                    status.Text = "切换中";
                    identity.Text = subtitle.Text = "";
                    empty.Text = "正在检查新应用…";
                    tab = 0;
                    RenderList();
                    await RefreshData();
                }
                finally { editingShortcut = false; if (!IsDisposed) shortcut.Enabled = refresh.Enabled; }
            };
        }
        else if (hasShortcutUI)
        {
            var links = new ContextMenuStrip();
            links.Items.Add("个人桌面…", null, async (_, _) => await EditShortcut());
            links.Items.Add("开始菜单 / 固定指引…", null, async (_, _) => await EditShortcut(startMenu: true));
            shortcut.Click += (_, _) => links.Show(shortcut, 0, shortcut.Height);
            shortcut.Disposed += (_, _) => links.Dispose();
        }

        ButtonStyle(resetLaunch, "恢复询问 ▾", PureWhite, AccentInk, 12, false);
        resetLaunch.Visible = false;
        if (hasShortcutUI && LabProfile.Current is { Host: not null, LaunchId: string id })
        {
            resetLaunch.Visible = true;
            var resetMenu = new ContextMenuStrip();
            if (LabProfile.Current.Session.AllowLockResume && !LabProfile.Current.Session.ExtendedLockWait)
            {
                var declare = resetMenu.Items.Add("本次退出预约 / 撤销…", null, (_, _) => ExitDeclaration.Show(this, lifetime));
                resetMenu.Opening += (_, _) => declare.Enabled = observing && !lifetime.IsCancellationRequested;
                resetLaunch.Text = "退出与偏好 ▾";
            }
            var repair = resetMenu.Items.Add("修复已变回原值的启动限制…", null, async (_, _) => await Manage(repair: true));
            resetMenu.Opening += (_, _) => repair.Enabled = dashboard.Action == ManagementAction.Restore && manage.Enabled && refresh.Enabled;
            PreferenceMenu.AddTo(resetMenu, this, id, LabProfile.Current.Session.AllowPreservedStart,
                () => { if (refresh.Enabled) refresh.PerformClick(); });
            resetLaunch.Click += (_, _) => resetMenu.Show(resetLaunch, 0, resetLaunch.Height);
            resetLaunch.Disposed += (_, _) => resetMenu.Dispose();
        }
        ButtonStyle(center, "应用中心", AccentSoft, AccentInk, 12, true);
        center.AccessibleName = example ? "应用中心演示" : "应用中心";
        center.Click += (_, _) =>
        {
            if (workspace is not { IsDisposed: false }) workspace = new StudyCenter(example);
            if (!workspace.Visible) workspace.Show(this);
            workspace.WindowState = FormWindowState.Normal;
            workspace.Activate();
        };
        sidebar.Controls.AddRange([logo, title, status, appCard, countCard, runningCard, launch, manage, refresh, shortcut, resetLaunch, center]);

        for (int i = 0; i < Tabs.Length; i++)
        {
            int index = i;
            var b = Tabs[i];
            ButtonStyle(b, "", PureWhite, Muted, 13, true);
            b.FlatAppearance.MouseOverBackColor = SurfaceSubtle;
            b.Click += (_, _) => { tab = index; RenderList(); };
            b.AccessibleRole = AccessibleRole.PageTab;
        }
        tabBar.Controls.AddRange([.. Tabs, tabLine, tabIndicator]);

        LabelStyle(footer, 12, Muted);
        LabelStyle(empty, 13, Muted);
        empty.TextAlign = ContentAlignment.MiddleCenter;

        FormClosing += (_, e) =>
        {
            lifetime.Cancel(e.CloseReason == CloseReason.UserClosing ? StopSource.MainWindow : StopSource.HostClosing);
            if (observing && e.CloseReason == CloseReason.UserClosing)
            {
                closeAfterObservation = e.Cancel = true;
                footer.Text = "正在停止观察…";
            }
        };
        Controls.AddRange([sidebar, divider, tabBar, list, footer]);
        Shown += async (_, _) => await RefreshData();
        Activated += async (_, _) =>
        {
            // Refresh on return instead of polling in the background.
            if (!example && !observing && !managing && !editingShortcut && refresh.Enabled &&
                snapshot is { } current && DateTimeOffset.Now - current.Time > TimeSpan.FromSeconds(10))
                await RefreshData();
        };

        ready = true;
        MinimumSize = SizeFromClientSize(new Size(Px(800), Px(520)));
        var area = Screen.FromControl(this).WorkingArea;
        ClientSize = new Size(Math.Min(Px(1020), area.Width - Px(40)), Math.Min(Px(660), area.Height - Px(60)));
        PerformLayout();
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (!ready) return;

        int w = ClientSize.Width, h = ClientSize.Height;
        int sideW = Math.Clamp((int)(w * 0.34), Px(300), Px(348));
        int pad = Px(22);
        int innerSide = sideW - pad * 2;

        sidebar.SetBounds(0, 0, sideW, h);
        divider.SetBounds(sideW, 0, 1, h);

        // Left sidebar top brand
        logo.SetBounds(pad, Px(22), Px(28), Px(28));
        title.SetBounds(pad + Px(38), Px(17), innerSide - Px(120), Px(26));
        center.SetBounds(pad + innerSide - Px(82), Px(12), Px(82), Px(30));
        status.SetBounds(pad + Px(38), Px(43), innerSide - Px(38), Px(20));

        // Target application summary card
        int cardY = Px(82);
        int cardH = Px(148);
        appCard.SetBounds(pad, cardY, innerSide, cardH);
        identity.SetBounds(Px(12), Px(10), innerSide - Px(24), Px(28));
        heading.SetBounds(Px(14), Px(44), innerSide - Px(28), Px(34));
        subtitle.SetBounds(Px(14), Px(82), innerSide - Px(28), Px(54));

        // Side-by-side metric cards
        int metricY = cardY + cardH + Px(12);
        int gap = Px(10);
        int metricW = (innerSide - gap) / 2;
        int metricH = Px(88);
        countCard.SetBounds(pad, metricY, metricW, metricH);
        count.SetBounds(Px(14), Px(14), metricW - Px(24), Px(34));
        countLabel.SetBounds(Px(14), Px(52), metricW - Px(24), Px(22));

        runningCard.SetBounds(pad + metricW + gap, metricY, innerSide - metricW - gap, metricH);
        running.SetBounds(Px(14), Px(14), runningCard.Width - Px(24), Px(34));
        runningLabel.SetBounds(Px(14), Px(52), runningCard.Width - Px(24), Px(22));

        // Bottom-anchored action stack in sidebar
        int btnH = Px(38);
        int btnGap = Px(10);
        int bottomPad = Px(22);
        int refreshWidth = hasShortcutUI || canChoose ? (innerSide - btnGap) / 2 : innerSide;
        refresh.SetBounds(pad, h - bottomPad - btnH, refreshWidth, btnH);
        if (hasShortcutUI || canChoose) shortcut.SetBounds(refresh.Right + btnGap, refresh.Top, innerSide - refreshWidth - btnGap, btnH);
        manage.SetBounds(pad, refresh.Top - btnGap - btnH, innerSide, btnH);
        launch.SetBounds(pad, manage.Top - btnGap - btnH, innerSide, btnH);
        resetLaunch.SetBounds(pad, launch.Top - Px(30), innerSide, Px(26));

        // Right main pane
        int rightX = sideW + 1;
        int rightW = Math.Max(Px(320), w - rightX);
        int rightPad = Px(24);
        int tabH = Px(52);
        int footerH = Px(40);

        tabBar.SetBounds(rightX, Px(8), rightW, tabH);
        int tabW = (rightW - rightPad * 2) / Tabs.Length;
        for (int i = 0; i < Tabs.Length; i++)
        {
            Tabs[i].SetBounds(rightPad + tabW * i, Px(6), tabW, tabH - Px(8));
        }
        tabLine.SetBounds(rightPad, tabH - 1, rightW - rightPad * 2, 1);
        tabIndicator.SetBounds(Tabs[tab].Left, tabH - Px(3), Tabs[tab].Width, Px(3));

        int listTop = tabBar.Bottom + Px(6);
        int listH = Math.Max(Px(100), h - listTop - footerH - Px(6));
        list.SetBounds(rightX + rightPad, listTop, rightW - rightPad * 2, listH);
        footer.SetBounds(rightX + rightPad, h - footerH, rightW - rightPad * 2, footerH - Px(6));

        LayoutRows();
    }

    private void LayoutRows()
    {
        int y = list.AutoScrollPosition.Y;
        foreach (Control child in list.Controls)
        {
            int h = child == empty ? list.ClientSize.Height : Px(68);
            child.SetBounds(0, y, list.ClientSize.Width, h);
            y += h;
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == (Keys.Control | Keys.M)) { center.PerformClick(); return true; }
        if (keyData == (Keys.Control | Keys.Tab) || keyData == (Keys.Control | Keys.Shift | Keys.Tab))
        {
            int direction = keyData.HasFlag(Keys.Shift) ? -1 : 1;
            var next = Tabs[(tab + direction + Tabs.Length) % Tabs.Length];
            if (next.Enabled) { next.PerformClick(); next.Focus(); }
            return true;
        }
        if (keyData != Keys.F5) return base.ProcessCmdKey(ref msg, keyData);
        if (refresh.Enabled) refresh.PerformClick();
        return true;
    }

    private async Task StartSession()
    {
        if (observing || managing || editingShortcut || example || snapshot == null || LabProfile.Current is not { CanManage: true } profile) return;
        observing = true;
        launch.Enabled = manage.Enabled = shortcut.Enabled = false;
        var progress = new Progress<string>(text =>
        {
            if (!observing || closeAfterObservation || IsDisposed) return;
            footer.Text = sessionNote = text;
            if (refresh.Enabled) refresh.PerformClick();
        });
        var token = lifetime.Token;
        try { sessionNote = (await LaunchFlow.Run(this, profile, progress, lifetime)).Text; }
        catch (OperationCanceledException) { sessionNote = "会话观察已停止。"; }
        catch (Exception ex) when (ex is not OutOfMemoryException) { sessionNote = "本次观察暂停：" + ex.Message; }
        finally
        {
            observing = false;
            if (!IsDisposed)
            {
                if (closeAfterObservation) Close();
                else
                {
                    if (token.IsCancellationRequested)
                    {
                        lifetime.Dispose();
                        lifetime = new();
                    }
                    await RefreshData();
                }
            }
        }
    }

    private async Task Manage(bool repair = false)
    {
        if (snapshot == null || managing || observing || editingShortcut) return;
        if (example)
        {
            var message = sandbox.Managed ? "按备份恢复模拟任务和服务的初始设置。" : string.Join("\n", sandbox.Preview().Changes.Select(Policy.Describe));
            if (MessageBox.Show(this, message + "\n\n仅修改内存中的虚构示例。已运行的组件保持运行，关闭后丢弃模拟状态。", "模拟操作", MessageBoxButtons.OKCancel, MessageBoxIcon.Information) == DialogResult.OK)
            {
                sandbox.Toggle();
                await RefreshData();
            }
            return;
        }
        if (dashboard.Action == ManagementAction.Preview) { Details("启动管理 · 只读", ManagementDialog.Preview(snapshot)); return; }
        if (dashboard.Action == ManagementAction.Enable && Policy.Block(snapshot) is string reason)
        {
            MessageBox.Show(this, reason + "\n\n处理后请点击「重新检查」。", "暂不接管", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        managing = true;
        manage.Enabled = refresh.Enabled = launch.Enabled = false;
        sessionNote = "";
        try
        {
            bool restore = dashboard.Action is ManagementAction.Restore or ManagementAction.Recover;
            if (repair)
            {
                if (restore && await ManagementDialog.OpenAsync(false, repair: true)) sessionNote = "已按备份重新核对启动限制。";
                return;
            }
            if (await ManagementDialog.OpenAsync(restore))
            {
                sessionNote = restore ? "已回读确认原配置。" : "启动限制已回读确认。原有进程尚未处理；关闭管家不会解除管理。";
                if (restore && !IsDisposed && !lifetime.IsCancellationRequested) await EditShortcut(removeOnly: true);
                if (restore && !IsDisposed && !lifetime.IsCancellationRequested) await EditShortcut(removeOnly: true, startMenu: true);
            }
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223) { MessageBox.Show(this, "已取消授权，未执行操作。"); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "授权未完成"); }
        finally { managing = false; if (!IsDisposed) await RefreshData(); }
    }

    private async Task EditShortcut(bool removeOnly = false, bool startMenu = false)
    {
        if (example || editingShortcut || observing || (managing && !removeOnly) ||
            LabProfile.Current is not { CanManage: true, LaunchId: not null } profile) return;
        editingShortcut = true;
        shortcut.Enabled = false;
        try
        {
            if (await ShortcutDialog.Show(this, profile, lifetime.Token, removeOnly, startMenu) is string result)
                footer.Text = sessionNote = removeOnly ? "已回读确认原配置。" + result : result;
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!IsDisposed) MessageBox.Show(this, ex.Message, "未完成快捷方式操作", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        finally
        {
            editingShortcut = false;
            if (!IsDisposed && !managing && !lifetime.IsCancellationRequested) await RefreshData();
        }
    }

    private async Task RefreshData()
    {
        var request = ++scanSequence;
        manage.Enabled = shortcut.Enabled = false;
        if (!observing) launch.Enabled = false;
        refresh.Enabled = false;
        refresh.Text = "检查中…";
        identity.Enabled = false;
        foreach (var b in Tabs) b.Enabled = false;
        footer.Text = "正在核验本地安装记录、启动入口和进程…";
        if (snapshot == null) { heading.Text = "正在读取本机状态"; count.Text = running.Text = "—"; }
        try
        {
            var (scan, info) = await Task.Run(() =>
            {
                var data = selected == null ? Program.Load(example) : new WindowsInventory(selected).Scan();
                return (data, example ? null : Dashboard.Read(data));
            });
            if (IsDisposed || request != scanSequence) return;
            if (example) scan = sandbox.Render(scan);
            snapshot = scan;
            dashboard = info ?? (sandbox.Managed ? new("模拟 · 已设置", ManagementAction.Restore) : new("模拟 · 未管理", ManagementAction.Enable));
            ApplyDashboard(scan);
            var profile = example ? null : LabProfile.Current;
            footer.Text = $"{scan.Time:HH:mm:ss} 已检查  ·  " + (scan.Example ? "仅演示界面，不是本机状态" :
                dashboard.ExpectedVersion != null ? "版本不匹配，原有配置可能仍然生效，请查看概览" :
                profile?.Host != null ? "关闭窗口不会撤销启动限制" :
                scan.Install.State == Installation.Verified && !scan.Tested ? "此版本尚未完整验证，仅展示所见事实" : "仅检查已知组件，不更改任何设置") + "  ·  点击条目查看详情";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (IsDisposed || request != scanSequence) return;
            snapshot = null;
            launch.Visible = observing;
            if (observing) { launch.Text = "停止观察（不退出应用）"; launch.Enabled = !lifetime.IsCancellationRequested; }
            manage.Enabled = false;
            status.Text = "未确认";
            identity.Text = "";
            heading.Text = "无法完成检查";
            subtitle.Text = "未获得可靠结果，不代表应用未安装。";
            count.Text = running.Text = "—";
            footer.Text = selected == null ? "请检查本地规则文件后按 F5 重试。" : "按 F5 重试，或点击「切换应用」重新打开规则。";
            empty.Text = ex is IOException ? ex.Message : "无法读取或解析规则及系统状态：" + ex.GetType().Name;
        }
        finally
        {
            if (!IsDisposed && request == scanSequence)
            {
                if (snapshot?.Warnings.FirstOrDefault() is string warning) footer.Text = warning;
                else if (snapshot != null && sessionNote != "") footer.Text = sessionNote;
                refresh.Enabled = true;
                refresh.Text = "重新检查";
                if (canChoose) shortcut.Enabled = !editingShortcut;
                foreach (var b in Tabs) b.Enabled = true;
                RenderList();
            }
        }
    }

    private void ShowIdentity()
    {
        if (snapshot is not { } s) return;
        Details(s.Name + " · 安装详情", $"{s.Install.Note}\n\n版本：{s.Install.Version ?? "无法确认"}\n安装位置：{s.Install.Root ?? "无法确认"}\n\n本次扫描仅读取规则指定的本地信息。启动配置不代表实际启动历史。进程数和运行中的服务数分别展示，不将服务宿主的其他服务算入应用。");
    }

    private void Details(string caption, string details, Func<string>? review = null)
    {
        using var dialog = new Form
        {
            Text = caption,
            ShowInTaskbar = false,
            StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(Px(600), Px(290)),
            MinimizeBox = false,
            MaximizeBox = false,
            BackColor = PureWhite,
            Padding = new Padding(Px(24))
        };
        var close = new Button { Text = "关闭", Dock = DockStyle.Bottom, Height = Px(36), DialogResult = DialogResult.OK };
        ButtonStyle(close, "关闭", PrimaryDark, PureWhite, 13, true);
        var content = new TextBox
        {
            Multiline = true,
            Dock = DockStyle.Fill,
            ReadOnly = true,
            BorderStyle = BorderStyle.None,
            Text = details.ReplaceLineEndings(Environment.NewLine),
            ScrollBars = ScrollBars.Vertical,
            BackColor = PureWhite,
            ForeColor = Ink,
            Font = footer.Font
        };
        dialog.Controls.Add(content);
        dialog.Controls.Add(close);
        if (review != null)
        {
            dialog.Shown += async (_, _) =>
            {
                string report;
                try { report = await Task.Run(review); }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    report = "未能完成核对。请保留管理记录、当前管家和独立恢复包，检查应用版本、读取权限与配置提示后重试。不要手工覆盖启动项。";
                }
                if (dialog.IsDisposed || content.IsDisposed) return;
                content.Text = report.ReplaceLineEndings(Environment.NewLine);
            };
        }
        dialog.AcceptButton = dialog.CancelButton = close;
        dialog.Shown += (_, _) => close.Focus();
        dialog.ShowDialog(this);
    }

    private void RenderList()
    {
        list.SuspendLayout();
        foreach (var child in list.Controls.Cast<Control>().ToArray())
        {
            list.Controls.Remove(child);
            if (child != empty) child.Dispose();
        }
        list.AutoScrollPosition = Point.Empty;

        overviewTab.Text = "概览";
        startupTab.Text = "启动项";
        processTab.Text = "组件";
        recentTab.Text = "最近活动";
        int notices = (snapshot?.Warnings.Length ?? 0) + (snapshot?.Uncertain ?? 0);
        notesTab.Text = notices > 0 ? $"提示 {notices}" : "提示";
        for (int i = 0; i < Tabs.Length; i++)
        {
            Tabs[i].ForeColor = tab == i ? AccentInk : Muted;
        }
        tabIndicator.SetBounds(Tabs[tab].Left, tabBar.Height - Px(3), Tabs[tab].Width, Px(3));

        if (snapshot is { } s)
        {
            empty.Text = tab switch { 1 => "没有可展示的入口", 2 => "未发现可确认归属的运行组件", _ => "本次未发现入口冲突或读取限制" };
            if (tab == 0) RenderOverview(s);
            if (tab == 4) RenderRecent();
            if (tab == 1 && !example && dashboard.Action is ManagementAction.Restore or ManagementAction.Recover &&
                LabProfile.Current?.Host is { } host)
                AddRow("恢复", "核对启动配置与备份", "查看各项当前值是否匹配，不修改配置。", "只读检查", AccentInk, AccentSoft,
                    "正在核对管理记录、恢复包和当前配置…", () => RecoveryDetails(host));
            if (tab is 1 or 3)
            {
                foreach (var entry in s.Entries)
                {
                    if (tab == 3 && entry.Status is not (Startup.Unknown or Startup.Mismatch)) continue;
                    var (badge, tone, pill) = entry.Status switch
                    {
                        Startup.Enabled => ("已启用", AccentInk, AccentSoft),
                        Startup.Disabled => ("已禁用", Muted, NeutralSoft),
                        Startup.Manual => ("手动", Muted, NeutralSoft),
                        Startup.Missing => ("未发现", Muted, NeutralSoft),
                        Startup.Mismatch => ("归属不符", Amber, AmberSoft),
                        _ => ("未确认", Amber, AmberSoft)
                    };
                    var hint = entry.Kind == "登录启动" && entry.Status == Startup.Enabled ? "用户登录时可启动应用" : entry.Details.Split('\n')[0];
                    AddRow(entry.Kind, entry.Label, hint, badge, tone, pill, $"{entry.Kind}  ·  {badge}\n{entry.Name}\n\n{entry.Details}");
                }
            }
            if (tab == 2)
            {
                foreach (var group in s.Processes.GroupBy(p => (p.Role, p.Path)).OrderBy(g => g.Key.Role))
                {
                    var proc = group.First();
                    string kind = proc.Role switch { Role.Main => "主程序", Role.Tray => "托盘", _ => "后台" };
                    string ids = string.Join(", ", group.Select(p => p.Pid).Order());
                    AddRow(kind, proc.Label, proc.File, $"{group.Count()} 个进程", AccentInk, AccentSoft,
                        $"{proc.File}  ·  {kind}\n\n{proc.Path}\n\nPID：{ids}\n\n进程编号只用于本次展示，不作为结束进程的依据。");
                }
                foreach (var service in s.Entries.Where(e => e.Running == true))
                    AddRow(service.Kind, service.Label, service.Name, "运行中", AccentInk, AccentSoft, service.Name + "\n\n" + service.Details);
            }
            if (tab == 3)
            {
                foreach (var note in s.Warnings)
                    AddRow("提示", "读取或归属受限", note, "未计入", Amber, AmberSoft, note);
            }
        }

        if (list.Controls.Count == 0) list.Controls.Add(empty);
        LayoutRows();
        list.ResumeLayout(true);
        LayoutRows();
    }

    private void AddRow(string kind, string label, string hint, string badge, Color tone, Color pill, string detail, Func<string>? review = null)
    {
        var row = new Row(kind, label, hint, badge, tone, pill, heading: refresh.Font, body: footer.Font);
        row.Click += (_, _) => Details(label, detail, review);
        list.Controls.Add(row);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (!observing) lifetime.Dispose();
            logo.Image?.Dispose();
            empty.Dispose();
            foreach (var font in fonts) font.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed class Row : Button
    {
        private readonly string kind, label, hint, badge;
        private readonly Color tone, pill;
        private readonly Font heading;

        public Row(string kind, string label, string hint, string badge, Color tone, Color pill, Font heading, Font body)
        {
            this.kind = kind;
            this.label = label;
            this.hint = hint;
            this.badge = badge;
            this.tone = tone;
            this.pill = pill;
            this.heading = heading;
            Font = body;
            Cursor = Cursors.Hand;
            TabStop = true;
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            AccessibleName = $"{kind}，{label}，{hint}，{badge}，详情";
            DoubleBuffered = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            int D(int n) => (int)Math.Round(n * DeviceDpi / 96.0);
            g.Clear(ClientRectangle.Contains(PointToClient(MousePosition)) || Focused ? HoverSurface : PureWhite);

            void Draw(string t, Font f, Color c, int x, int y, int w, int h, TextFormatFlags extra = TextFormatFlags.Left) =>
                TextRenderer.DrawText(g, t, f, new Rectangle(x, D(y), w, D(h)), c,
                    extra | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            Draw(kind, Font, Muted, D(8), 0, D(76), 68);
            Draw(label, heading, Ink, D(92), 11, Width - D(236), 24);
            Draw(hint, Font, Muted, D(92), 35, Width - D(236), 20);

            var pillRect = new Rectangle(Width - D(132), D(21), D(92), D(26));
            using (var pillBrush = new SolidBrush(pill)) g.FillRectangle(pillBrush, pillRect);
            TextRenderer.DrawText(g, badge, Font, pillRect, tone,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

            using var line = new Pen(RuleLine);
            g.DrawLine(line, 0, Height - 1, Width, Height - 1);

            using var arrow = new Pen(Muted, Math.Max(1, D(2)));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.DrawLines(arrow, new Point[] { new(Width - D(22), D(29)), new(Width - D(17), D(34)), new(Width - D(22), D(39)) });

            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, ClientRectangle);
        }
    }
}

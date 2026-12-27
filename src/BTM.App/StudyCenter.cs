using BTM.Core;
using System.Diagnostics;

namespace BTM.App;

internal sealed partial class StudyCenter : Form
{
    private sealed class Target(string name, StudyRule? card = null, InstalledApp? installed = null)
    {
        internal string Name => name;
        internal StudyRule? Card => card;
        internal InstalledApp? Installed => installed;
        internal bool Native => Card == null && Installed == null;
        internal readonly StudySeries Series = new() { ExpectedVersion = card?.Version };
        internal readonly LifecycleTrace? Trace = card == null ? null : new(card);
        internal bool NewSegment;
        internal bool Answered;
        internal void Disconnect() { Series.BreakContinuity(); Trace?.Break(); NewSegment = Answered = false; }
        internal ActivationWindow? Arrival;
        internal BehaviorFacts? Saved;
        internal UsageGoal Goal;
        internal ListViewItem Row = new(name);
    }
    private readonly List<Target> targets = [];
    private readonly ListView apps = new() { Dock = DockStyle.Fill, View = View.Details, CheckBoxes = true, FullRowSelect = true,
        MultiSelect = false, HideSelection = false, BorderStyle = BorderStyle.None };
    private readonly TextBox detail = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
        BackColor = Color.White, BorderStyle = BorderStyle.None };
    private readonly Label message = new() { Dock = DockStyle.Bottom, Height = 44, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    private readonly Label arrivalNotice = new() { Dock = DockStyle.Top, Height = 62, Visible = false,
        Padding = new Padding(12, 0, 12, 0), TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false, AutoEllipsis = true };
    private readonly System.Windows.Forms.Timer countdown = new() { Interval = 500 };
    private readonly MenuStrip bar = new() { Dock = DockStyle.Top };
    private readonly StudyChart chart = new() { Visible = false };
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 5000 };
    private readonly Stopwatch elapsed = new();
    private bool busy;
    private LoginGuard? guard;
    private Target? followOnce, waitOnce;
    private UsageGoal EffectiveGoal(Target t) => t == followOnce && t == waitOnce ? UsageGoal.FinishTasks : t.Goal;
    private Target[]? paused;
    private readonly ToolStripMenuItem pause = new("暂停只读抽样") { ShortcutKeys = Keys.F8 };
    private readonly Button cancelGuard = new() { Dock = DockStyle.Bottom, Text = "限时维护中 · 立即停止维护", Height = 44, Visible = false };
    private readonly LabProfile? profile;
    private readonly bool demo;
    private Target? Current => apps.SelectedItems.Count == 1 ? apps.SelectedItems[0].Tag as Target : null;
    private Target[] Checked => targets.Where(t => t.Row.Checked && t.Installed == null).ToArray();
    private static readonly string[] labels = ["原桌面图标", "任务栏", "开始菜单", "外部链接", "文件关联", "主动退出", "异常退出", "自动重启", "更新重启"];

    internal StudyCenter() : this(false) { }
    internal StudyCenter(bool example)
    {
        demo = example;
        profile = demo ? null : LabProfile.Current;
        Text = demo ? "BTM · 应用中心 · 模拟数据" : "BTM · 应用中心";
        Font = new Font("Microsoft YaHei UI", 10);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(240, 239, 230);
        apps.BackColor = detail.BackColor = Color.FromArgb(250, 249, 243);
        apps.ForeColor = detail.ForeColor = Color.FromArgb(37, 47, 42);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        ClientSize = new Size(1030, 615);
        MinimumSize = new Size(790, 470);
        var panels = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Padding = new Padding(10) };
        panels.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48));
        panels.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52));
        panels.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        panels.Controls.Add(apps, 0, 0);
        var side = new Panel { Dock = DockStyle.Fill, BackColor = detail.BackColor, Padding = new Padding(12) };
        chart.Height = LogicalToDeviceUnits(120);
        side.Controls.AddRange([detail, chart]);
        panels.Controls.Add(side, 1, 0);
        Controls.AddRange([panels, cancelGuard, message, arrivalNotice, bar]);
        countdown.Tick += (_, _) => RefreshArrival();
        quick.Tick += async (_, _) => await ProbeName();
        Disposed += (_, _) => { EndWatch(); quick.Dispose(); countdown.Dispose(); };
        cancelGuard.Click += (_, _) => { guard?.Cancel(); if (!busy) Stop(); };
        apps.Columns.Add("应用 / 勾选观察", 202);
        apps.Columns.Add("来源", 100);
        apps.Columns.Add("进程", 72);
        apps.Columns.Add("私有内存", 112);
        apps.SizeChanged += (_, _) =>
        {
            int w = Math.Max(360, apps.ClientSize.Width - 8);
            int[] widths = [39, 21, 15, 25];
            for (int i = 0; i < widths.Length; ++i) apps.Columns[i].Width = w * widths[i] / 100;
        };
        apps.SelectedIndexChanged += (_, _) => Render();
        apps.ItemCheck += (_, _) => { if (watched != null) EndWatch(); };
        ToolStripMenuItem MenuGroup(string text)
        {
            var group = new ToolStripMenuItem(text);
            bar.Items.Add(group);
            return group;
        }
        void Command(ToolStripMenuItem group, string title, Action run) => group.DropDownItems.Add(title, null, (_, _) => Guard(run));
        if (demo)
        {
            var cards = StudyExample.Shelf();
            for (int i = 0; i < cards.Length; i++)
            {
                var t = new Target(cards[i].Name, cards[i]);
                Add(t, true);
                foreach (var p in StudyExample.Samples(i))
                {
                    t.Series.Add(p);
                    t.Trace?.Add(p);
                    if (t.Series.Baseline == null && p.Processes.Length > 0) t.Series.Mark();
                }
                t.Row.SubItems[1].Text = "模拟";
                t.Row.SubItems[2].Text = t.Series.Last!.Processes.Length.ToString();
                t.Row.SubItems[3].Text = SizeText(t.Series.Last.Bytes);
            }
            apps.CheckBoxes = false;
            bar.Items.Add("模拟数据 · 点击左侧应用查看用量、共享依赖与时间线");
            bar.Items.Add("模拟动态档案", null, (_, _) => ShowStudy());
            bar.Items.Add("模拟多卡对照", null, (_, _) => CompareSamples());
            bar.Items.Add("模拟非必要行为", null, (_, _) =>
            {
                using var view = new BehaviorDialog(cards[0], true, false, true);
                view.ShowDialog(this);
            });
            bar.Items.Add("模拟下载对照", null, (_, _) => StudyReport.Display(this, "浏览器下载 · 模拟", BrowserStudyPage.Describe()));
            message.Text = "演示不读取本机安装记录、知识卡或运行状态。所有统计均为虚构示例。";
            Shown += (_, _) => { if (apps.SelectedItems.Count == 0) apps.Items[0].Selected = true; Render(); };
            FormClosed += (_, _) => timer.Dispose();
            return;
        }
        var catalog = MenuGroup("应用");
        Command(catalog, "离线适配与现存后台…", () =>
        {
            if (busy || timer.Enabled || paused != null) { message.Text = "请先停止抽样。"; return; }
            using var panel = new CatalogDesk();
            panel.ShowDialog(this);
        });
        Command(catalog, "见微知识库：登录、后台与内存…", () =>
            StudyReport.Display(this, "见微知识库 · 离线参考", StudyReport.BackgroundLibrary()));
        Command(catalog, "可选适配模块与权限…", () => StudyReport.Display(this, "可选适配模块 · 交付范围", BrowserStudyPage.Modules));
        Command(catalog, "查看离线演示…", () => { using var exampleForm = new StudyCenter(true); exampleForm.ShowDialog(this); });
        catalog.DropDownItems.Add("对照 13 款应用的常见安装位置…", null, async (_, _) =>
        {
            if (busy || timer.Enabled || paused != null) { message.Text = "请先停止抽样再进行候选对照。"; return; }
            await Work(async () =>
            {
                using var stop = new CancellationTokenSource();
                void Cancel(object? sender, FormClosedEventArgs e) => stop.Cancel();
                FormClosed += Cancel;
                try
                {
                    var rows = await Task.Run(() => AppSurvey.Scan(stop.Token));
                    if (!IsDisposed) StudyReport.Display(this, "常见安装位置对照 · 单次只读", AppSurvey.Describe(rows));
                }
                catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
                finally { FormClosed -= Cancel; }
            });
        });
        catalog.DropDownItems.Add("发现已安装应用", null, async (_, _) => await Work(async () =>
        {
            var found = await Task.Run(StudyInventory.Discover);
            if (IsDisposed) return;
            apps.BeginUpdate();
            try
            {
                foreach (var t in targets.Where(t => t.Installed != null).ToArray()) Remove(t);
                foreach (var app in found) if (!Matched(app)) Add(new(app.Name, installed: app), false);
            }
            finally { apps.EndUpdate(); }
            message.Text = $"读取 {found.Length} 条卸载记录，按程序位置关联已有卡。未匹配的记录只用于生成候选，不会执行卸载命令。";
        }));
        Command(catalog, "从选中安装记录生成候选…", () =>
        {
            if (Current?.Installed is not { Candidate: string path } app) throw new InvalidOperationException("请选择带本地程序图标的安装记录，或自行选择程序。");
            Review(StudyInventory.Generate(path, app.Name));
        });
        Command(catalog, "选择已签名主程序生成候选…", () =>
        {
            using var pick = new OpenFileDialog { Filter = "Program Files 中的主程序|*.exe", AddToRecent = false, DereferenceLinks = false };
            if (pick.ShowDialog(this) == DialogResult.OK) Review(StudyInventory.Generate(pick.FileName, Path.GetFileNameWithoutExtension(pick.FileName)));
        });
        catalog.DropDownItems.Add("查找安装目录中的同签名候选…", null, async (_, _) => await DiscoverNearby());
        Command(catalog, "从当前运行实例补充子组件…", () => Review(StudyDiscovery.Expand(Card())));
        Command(catalog, "签名复核并预览版本更新…", () =>
        {
            var current = Card();
            Review(StudyInventory.RefreshVersion(current), current);
        });
        Command(catalog, "非必要行为治理（只读核对）…", () =>
        {
            if (timer.Enabled || paused != null || guard != null)
                throw new InvalidOperationException("请先停止抽样或维护，再进入核对。");
            var card = Card();
            var library = StudyLibrary.Load(true).Select(x => x.Rule).ToArray();
            bool same = library.Any(x => x.Encode().SequenceEqual(card.Encode())) && card.Version != "未知" &&
                StudyInventory.CheckVersion(card) == card.Version;
            bool shared = library.Any(x => x.Key != card.Key && x.Shares(card));
            using var view = new BehaviorDialog(card, same, shared, false);
            view.ShowDialog(this);
        });
        Command(catalog, "查看行为档案与待核实项…", ShowStudy);
        Command(catalog, "对照已勾选卡的观察进度…", CompareSamples);
        Command(catalog, "导入 / 更新只读知识卡…", Import);
        Command(catalog, "导出选中知识卡…", Export);
        Command(catalog, "回退到上一份知识卡…", () => Review(StudyLibrary.Previous(Card()) ?? throw new InvalidOperationException("没有可用的旧版本。")));
        Command(catalog, "忘记选中知识卡…", () =>
        {
            var card = Card();
            if (timer.Enabled || paused != null) throw new InvalidOperationException("请先停止抽样再移除知识卡。");
            if (!Yes("删除此应用的本地知识卡、上一版、观察偏好和反馈计数？不改变应用或启动配置。")) return;
            StudyLibrary.Forget(card);
            Remove(Current!);
        });
        var goals = MenuGroup("跟随目标");
        foreach (var goal in Enum.GetValues<UsageGoal>())
            Command(goals, StudyReport.GoalName(goal) + "…", () => ChangeGoal(goal));
        var watch = MenuGroup("观察");
        watch.DropDownItems.Add("从空闲开始跟随选中卡（不限打开方式）", null, async (_, _) => await StartIdle(false));
        watch.DropDownItems.Add("本次等待任务（仅观察，不保存目标）", null, async (_, _) => await StartIdle(true));
        async Task StartIdle(bool wait)
        {
            if (busy || paused != null || timer.Enabled || Current is not { Card: not null } target) return;
            waitOnce = wait ? target : null;
            foreach (var t in targets) t.Row.Checked = t == target;
            followOnce = target;
            target.Disconnect();
            await Sample();
            if (IsDisposed) return;
            if (followOnce != target || target.Series.Last is not { State: RuntimeState.Absent } before ||
                before.Version != target.Card.Version || string.IsNullOrWhiteSpace(before.Version) || before.Version == "未知")
            {
                Stop(); message.Text = "未建立版本一致的空闲基线，不跟随。可使用普通只读抽样。"; return;
            }
            elapsed.Restart(); timer.Start();
            message.Text = wait ? "已就绪 · 本次等待任务，归零后继续观察，最长 30 分钟。请自行核对任务并停止抽样。" :
                "已就绪 · 请照常打开应用。前 90 秒加快检查，不接管应用或推断具体入口。";
        }
        watch.DropDownItems.Add("检查勾选应用", null, async (_, _) => await Sample());
        watch.DropDownItems.Add("每 5 秒抽样，最多 30 分钟", null, async (_, _) =>
        {
            if (busy || paused != null || timer.Enabled || Checked.Length == 0) return;
            foreach (var t in Checked) t.Disconnect();
            elapsed.Restart(); timer.Start(); await Sample();
        });
        watch.DropDownItems.Add(pause);
        pause.Click += async (_, _) => await TogglePause();
        Command(watch, "停止抽样", Stop);
        Command(watch, "记住各卡的勾选状态", () =>
        {
            foreach (var t in targets.Where(t => t.Card != null)) StudyLibrary.SetWatch(t.Card!, t.Row.Checked);
            message.Text = "下次打开中心时恢复勾选，不会自动抽样。";
        });
        Command(watch, "将选中应用当前用量设为基线", () => { Current?.Series.Mark(); Render(); });
        Command(watch, "检查文件 / 协议关联…", () => CheckAssociation(null));
        var follow = MenuGroup("观察外部启动");
        string[] routes = [.. labels.Take(5), "Windows 搜索", "其他应用调用"];
        for (int i = 0; i < routes.Length; i++)
        {
            int source = i;
            follow.DropDownItems.Add(routes[i] + "…", null, async (_, _) =>
            {
                if (busy || paused != null || Current is not { Installed: null } target) return;
                try
                {
                    if (targets.Any(t => t.Arrival != null))
                        throw new InvalidOperationException("正在等待外部启动，请按顶部提示打开应用，或先取消本次等待。");
                    if (source is 3 or 4 && !CheckAssociation(source == 4)) return;
                    if (!Yes($"先检查 {target.Name} 是否已退出，再等待 90 秒。请在提示就绪后自行通过「{routes[source]}」打开。\n\n仅记录出现时间与指定入口的关联线索，不读取地址或文件内容，不接管进程。接着只读抽样最多 30 分钟，可随时停止。")) return;
                    if (busy || IsDisposed) return;
                    var previous = target.Series.Last;
                    target.Row.Checked = true;
                    await Sample();
                    if (IsDisposed || !targets.Contains(target) || !target.Row.Checked || target.Series.Last is not { State: RuntimeState.Absent } before ||
                        ReferenceEquals(previous, before) || before.Version != (target.Card?.Version ?? profile?.Version) ||
                        string.IsNullOrWhiteSpace(before.Version) || before.Version == "未知" ||
                        DateTimeOffset.Now - before.At > TimeSpan.FromSeconds(10)) throw new InvalidOperationException("未能建立空闲基线，不能判定新的外部启动。");
                    if (!timer.Enabled) { elapsed.Restart(); timer.Start(); }
                    BeginArrival(target, before.At, routes[source]);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException) { Failure(ex); }
            });
        }
        follow.DropDownItems.Add(new ToolStripSeparator());
        Command(follow, "取消本次等待（继续抽样）", () => CancelArrival("已取消外部启动等待"));
        Command(catalog, "保存本轮行为摘要…", () => SaveFacts(false));
        Command(catalog, "清除当前卡的行为摘要…", () => SaveFacts(true));
        Command(catalog, "根据本地反馈复核知识卡…", ReviewFeedback);
        var needs = new ToolStripMenuItem("本地需求建议");
        watch.DropDownItems.Add(needs);
        Command(needs, "查看依据与建议…", ShowNeeds);
        foreach (var goal in Enum.GetValues<UsageGoal>())
            Command(needs, "记录本段：" + Answer(goal) + "…", () => EditNeeds(NeedEdit.Append, goal));
        Command(needs, "记录本段：不确定…", () => EditNeeds(NeedEdit.Append));
        Command(needs, "撤回最近一条…", () => EditNeeds(NeedEdit.Undo));
        Command(needs, "清空本版需求记录…", () => EditNeeds(NeedEdit.Clear));
        var tasks = new ToolStripMenuItem("标注样本任务（仅本窗口）");
        watch.DropDownItems.Add(tasks);
        foreach (string label in WorkPage.Labels)
            Command(tasks, label, () =>
            {
                if (Current is not { Card: not null } target || target.Series.Last is not { } point ||
                    target.Series.Work.Current.Presence == Presence.Unknown)
                    throw new InvalidOperationException("请先选中有完整同版样本的只读卡。");
                var evidence = target.Series.Work.Current;
                target.Series.Note(point.At, $"用户标注此样本：{label} · {WorkPage.State(evidence)} · {WorkPage.Counters(evidence)}");
                Render();
            });
        var feedback = MenuGroup("标注本次行为");
        for (int i = 0; i < labels.Length; i++)
        {
            int label = i;
            Command(feedback, labels[i], () =>
            {
                if (Current is not { Installed: null } t || t.Series.Last == null) throw new InvalidOperationException("请先选中有样本的应用。");
                var suffix = t.Card == null ? "" : $"（本卡累计 {StudyLibrary.Feedback(t.Card, label)} 次）";
                t.Series.Note(DateTimeOffset.Now, "用户标注：" + labels[label] + suffix);
                Render();
            });
        }
        if (profile?.Host != null)
        {
            var manage = MenuGroup("本机管理");
            Command(manage, "批量限制 / 恢复登录项…", () => LoginBatch.Show(this, profile));
            Command(manage, "限时维护当前用户登录项…", () =>
            {
                if (guard != null || paused != null) return;
                if (!Yes($"仅限 {profile.Rule.DisplayName} 在本次管理事务内的当前用户登录项。\n\n未来最多 30 分钟内，若应用已退出，原登录项连续两次与备份精确匹配，将自动重新移除一次，不另弹窗。不能判断回写者，期间请勿自行恢复该项。\n\n不会修改任务、服务或其他应用。关闭窗口、停止抽样、中断或冲突即撤销。是否授权？")) return;
                EndWatch();
                guard = new LoginGuard(profile);
                targets.Single(t => t.Native).Row.Checked = true;
                cancelGuard.Visible = true;
                elapsed.Restart(); timer.Start();
                message.Text = "仅本次允许维护一个登录项，最多 30 分钟。";
            });
        }
        timer.Tick += async (_, _) =>
        {
            if (!timer.Enabled || paused != null) return;
            if (elapsed.Elapsed >= TimeSpan.FromMinutes(30)) { Stop(); return; }
            if (!busy) await Sample();
        };
        FormClosing += (_, _) => guard?.Cancel();
        FormClosed += (_, _) => { timer.Dispose(); if (!busy) EndGuard(); };
        if (profile?.Host != null) Add(new(profile.Rule.DisplayName), true);
        Guard(() => { foreach (var item in StudyLibrary.Load()) Add(new(item.Rule.Name, item.Rule), item.Watch); });
        if (apps.Items.Count > 0) apps.Items[0].Selected = true;
        message.Text = "只读观察 · 本窗口不驻留，关闭即停止。勾选卡片后从「观察」开始，安装记录不会自动扫描。";
        Render();
    }
    private bool CheckAssociation(bool? file)
    {
        if (Current is not { Installed: null } t) throw new InvalidOperationException("请先选择应用卡片。");
        using var form = new Form { StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(510, 155), Font = Font,
            Text = "核对默认打开方式 · 只读" };
        var field = new TextBox { Left = 16, Top = 58, Width = 300, MaxLength = 32 };
        var ok = new Button { Text = "核对", Left = 335, Top = 56, Width = 150, Height = 38, DialogResult = DialogResult.OK };
        form.Controls.AddRange([field, ok, new Label { Left = 16, Top = 12, Width = 480, Height = 43,
            Text = "只输入扩展名或协议名（例如 .mp4、https），不输入实际文件、网址或内容。" }]);
        if (form.ShowDialog(this) != DialogResult.OK) return false;
        if (file.HasValue && field.Text.Trim().StartsWith('.') != file.Value) throw new InvalidOperationException("输入类别与所选入口不符。");
        string folder = t.Card?.Folder ?? profile!.Rule.DefaultFolder;
        string main = t.Card?.Main ?? profile!.Rule.Main;
        bool match = EntryEvidence.Handler(field.Text.Trim(), StudyInventory.Roots.Select(root => Path.Combine(root, folder, main)));
        t.Series.Note(DateTimeOffset.Now, (field.Text.Trim().StartsWith('.') ? "文件关联" : "协议关联") + (match ? "指向登记路径，非实际唤起证明" : "未核对到登记路径"));
        Render();
        return match;
    }
    private void ReviewFeedback()
    {
        var card = Card();
        var counts = StudyLibrary.Counts(card);
        string evidence = string.Join("\n", labels.Select((label, i) => label + "：" + counts[i]));
        var tips = new List<string>();
        if (counts.Take(5).Sum() > 0) tips.Add("有外部入口标注，请核对快捷方式及默认打开方式。");
        if (counts[6] + counts[7] + counts[8] > 0) tips.Add("存在异常或重启标注，不可据退出码推断主动退出。请核对主进程与更新组件。");
        if (Current?.Series.Last?.Version is string version && card.Version != version) tips.Add("当前版本与知识卡不同，建议用原始程序重新生成候选、比较后再更新。");
        MessageBox.Show(this, evidence + "\n\n" + (tips.Count == 0 ? "没有足够的修正证据。" : string.Join("\n", tips)) +
            "\n标注按本机卡片路径累计，可能跨版本，不是自动识别结论。可导出卡片修改角色后重新导入。", "复核建议 · 不自动改规则");
    }
    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg != 0x218 || (int)m.WParam is not (6 or 7 or 18) || timer == null || !timer.Enabled || IsDisposed) return;
        if (elapsed.Elapsed >= TimeSpan.FromMinutes(30)) { Stop(); return; }
        EndWatch();
        CancelArrival("电源状态变化，外部启动观察已中断");
        foreach (var t in Checked)
        {
            t.Disconnect();
            t.Series.Add(new(DateTimeOffset.Now, [], false, null, null));
            t.Series.Note(DateTimeOffset.Now, "电源恢复，下一轮重新只读核对");
        }
    }
    // Keep the requested source visible independently of the five-second sample footer.
    private void BeginArrival(Target target, DateTimeOffset at, string source)
    {
        target.Arrival = new(at, source);
        if (target.Series.Last is { } before && before.At == at && Eligible(target))
        {
            EndWatch();
            WatchPoint(target, before);
        }
        target.Series.Note(at, $"等待外部启动 · 预选「{source}」");
        countdown.Start();
        RefreshArrival();
        Render();
    }
    private void RefreshArrival()
    {
        var target = targets.Find(t => t.Arrival != null);
        if (target?.Arrival is not { } window) { countdown.Stop(); return; }
        int seconds = window.Remaining(DateTimeOffset.Now);
        if (!target.Row.Checked || seconds == 0)
        {
            CancelArrival(seconds == 0 ? "等待已结束，未在时限内确认启动。可重新选择入口。" : "取消勾选，已停止等待外部启动");
            return;
        }
        arrivalNotice.BackColor = Color.FromArgb(0, 100, 94);
        arrivalNotice.ForeColor = Color.White;
        arrivalNotice.Text = $"观察就绪 · 请现在从「{window.Source}」打开 {target.Name}（剩余 {seconds} 秒）\n无需等待下一次抽样。入口是你的预选，管家只核对应用是否启动。";
        arrivalNotice.Visible = true;
        if (arrivalNotice.Top < bar.Bottom) bar.SendToBack();
    }
    private void CancelArrival(string reason)
    {
        if (targets.Find(t => t.Arrival != null) is not { } target) return;
        FinishArrival(target, DateTimeOffset.Now, reason);
        Render();
    }
    private void FinishArrival(Target target, DateTimeOffset at, string result)
    {
        countdown.Stop();
        target.Arrival = null;
        if (watched == target && followOnce != target) EndWatch();
        target.Series.Note(at, result);
        arrivalNotice.BackColor = Color.FromArgb(228, 238, 250);
        arrivalNotice.ForeColor = Color.FromArgb(25, 50, 86);
        arrivalNotice.Text = $"{target.Name} · {result}";
    }
    internal void FocusCard(string key)
    {
        var target = targets.FirstOrDefault(t => t.Card?.Key == key);
        if (target == null) { message.Text = "知识卡已变化，请刷新首页。"; return; }
        target.Row.Selected = true;
        target.Row.EnsureVisible();
        Render();
    }
    internal void ChooseTarget(string? key, bool observe)
    {
        var selected = targets.FirstOrDefault(t => t.Card?.Key == key);
        if (selected == null)
        {
            Shown += (_, _) => message.Text = "未找到当前知识卡，未开始观察。请刷新首页。";
            return;
        }
        Shown += (_, _) => { selected.Row.Selected = true; selected.Row.EnsureVisible(); Render(); };
        if (!observe || demo) return;
        foreach (var t in targets) t.Row.Checked = t == selected;
        waitOnce = null;
        followOnce = selected;
        StartWatching();
    }
    internal void StartWatching()
    {
        if (demo) return;
        Shown += async (_, _) => { elapsed.Restart(); timer.Start(); await Sample(); };
    }
    private void ShowStudy()
    {
        if (Current is not { Card: { } card } target) { message.Text = "请先选中一张只读知识卡。"; return; }
        var common = target.Series.Last is { } last ? targets.Where(t => t.Card != null && t.Series.Last != null)
            .SelectMany(t => ComponentContext.CommonInstances(card, last, t.Card!, t.Series.Last!)).Distinct().ToArray() : [];
        StudyReport.Display(this, "行为档案 · 只读", StudyReport.Describe(card, targets.Select(t => t.Card).OfType<StudyRule>(),
            target.Series.Last, target.Saved, target.Series.Behavior.Facts, EffectiveGoal(target), demo, target.Trace, common, target.Series.Work.Current));
    }
    private void CompareSamples()
    {
        var selected = (demo ? targets.ToArray() : Checked).Where(t => t.Card != null).ToArray();
        if (selected.Length is 0 or > 16) { message.Text = "请勾选 1 至 16 张只读卡。"; return; }
        var cards = targets.Select(t => t.Card).OfType<StudyRule>().ToArray();
        var lines = new List<string> { demo ? "模拟 · 虚构样本" : "仅对照只读卡各自最后的样本，不是实时同步快照。",
            "周期指本段空闲 → 主程序 → 稳定归零。多次归零不代表任务完成，也不增加管理权限。" };
        foreach (var target in selected)
        {
            var card = target.Card!;
            var point = target.Series.Last;
            var protocol = StudyProtocol.Review(card, cards, point, target.Trace);
            var level = Adaptation.Assess(card, cards, point, target.Trace).Level;
            lines.Add("");
            lines.Add($"{card.Name} · {level} · {protocol.Cycles} 个完整周期 · " + (point?.At.LocalDateTime.ToString("MM-dd HH:mm:ss") ?? "无样本"));
            lines.Add(ObservationPlan.For(card, ApplicationStudy.Describe(card, cards, point), target.Goal).Question);
            lines.Add(StudyReport.NextSamples(protocol));
        }
        StudyReport.Display(this, "多卡对照 · 只读", string.Join("\r\n", lines));
    }
    private void ChangeGoal(UsageGoal goal)
    {
        var card = Card();
        var t = Current!;
        if (timer.Enabled || paused != null) throw new InvalidOperationException("请先停止当前抽样。");
        var plan = ObservationPlan.For(card, ApplicationStudy.Describe(card, [], t.Series.Last), goal);
        if (!Yes($"{card.Name} · {card.Version}\n{plan.Boundary}\n\n仅影响本版卡片的单卡跟随时长（上限 30 分钟），不改变启动或清理。保存到当前账户？")) return;
        if (busy || timer.Enabled || paused != null || !targets.Contains(t)) return;
        StudyLibrary.StoreGoal(card, t.Goal, goal);
        t.Goal = goal;
        Render();
    }
    private void SaveFacts(bool clear)
    {
        var card = Card();
        var target = Current!;
        var book = target.Series.Behavior;
        var prior = target.Saved ?? throw new InvalidOperationException("无法核对已保存的摘要。");
        if (!clear && (target.Series.Last is not { Complete: true } point || point.Version != card.Version ||
            string.IsNullOrWhiteSpace(point.Version) || point.Version == "未知" || book.Facts == new BehaviorFacts()))
            throw new InvalidOperationException("请先取得与本卡版本一致的完整样本和行为记录。");
        var next = clear ? new BehaviorFacts() : prior.Plus(book.Facts);
        if (!Yes(clear ? "清除当前版本的行为摘要并重新统计？不删除知识卡或修改应用。" :
            $"仅保存 {card.Name} 当前卡片版本的累计次数到本账户，不保存进程、时间线或路径。保存后重新开始统计。\n\n{next.Summary}\n\n仅供建议，不会授权管理或清理。")) return;
        if (busy || !targets.Contains(target) || !clear && (target.Series.Last is not { Complete: true } live ||
            live.Version != card.Version || prior.Plus(book.Facts) != next))
            throw new InvalidOperationException("抽样期间数据发生变化，请重新核对。");
        StudyLibrary.StoreFacts(card, prior, next);
        target.Saved = next;
        book.Reset();
        Render();
    }
    private void EndGuard()
    {
        guard?.Dispose();
        guard = null;
        if (!IsDisposed) cancelGuard.Visible = false;
    }
    private async Task TogglePause()
    {
        if (busy || demo) return;
        if (paused == null)
        {
            if (!timer.Enabled || guard != null || targets.Any(t => t.Arrival != null))
            {
                message.Text = "仅可暂停普通只读抽样。维护和外部启动等待请直接停止。";
                return;
            }
            EndWatch();
            paused = Checked;
            timer.Stop(); // The original 30-minute wall-time limit keeps running.
            foreach (var t in targets) t.Disconnect();
            pause.Text = "继续只读抽样";
            message.Text = "已暂停 · F8 继续，原 30 分钟期限不延长。启动限制不变。";
            Render();
            return;
        }
        if (elapsed.Elapsed >= TimeSpan.FromMinutes(30) || !Checked.SequenceEqual(paused))
        {
            Stop(); message.Text = "原观察已到期或勾选已变化，请重新开始。"; return;
        }
        paused = null; pause.Text = "暂停只读抽样";
        timer.Start(); await Sample();
    }
    private void Stop()
    {
        EndWatch();
        EndGuard();
        paused = null;
        pause.Text = "暂停只读抽样";
        if (IsDisposed) return;
        CancelArrival("抽样已停止，外部启动观察已结束");
        bool redraw = waitOnce != null;
        followOnce = waitOnce = null;
        foreach (var t in targets) t.NewSegment = true;
        if (redraw && !Disposing) Render();
        timer.Stop(); elapsed.Stop(); message.Text = "已停止定时抽样与限时维护，不会关闭应用。";
    }
    private bool Matched(InstalledApp app) => targets.Any(t => t.Card != null && StudyInventory.Roots.Any(root =>
        string.Equals(app.Candidate, Path.Combine(root, t.Card.Folder, t.Card.Main), StringComparison.OrdinalIgnoreCase)));
    private void Add(Target t, bool check)
    {
        if (!demo && t.Card != null)
        {
            try { t.Saved = StudyLibrary.Facts(t.Card); }
            catch (Exception e) when (e is not OutOfMemoryException) { t.Saved = null; }
            try { t.Goal = StudyLibrary.Goal(t.Card); }
            catch (Exception e) when (e is not OutOfMemoryException) { t.Series.Note(DateTimeOffset.Now, "无法读取观察目标，使用默认只读跟随。"); }
        }
        t.Row.Tag = t;
        t.Row.SubItems.AddRange([t.Native ? "授权应用" : t.Card != null ? "只读卡" : "安装记录", "—", "—"]);
        t.Row.Checked = check;
        targets.Add(t);
        apps.Items.Add(t.Row);
    }
    private void Remove(Target t)
    {
        if (watched == t) EndWatch();
        if (t.Arrival != null) CancelArrival("应用卡已变更，外部启动观察已结束");
        targets.Remove(t); t.Row.Remove();
    }
    private StudyRule Card() => Current?.Card ?? throw new InvalidOperationException("请先选中一张只读卡。");
    private bool Yes(string text) => MessageBox.Show(this, text, "应用中心", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
    private void Guard(Action run)
    {
        if (busy) return;
        try { run(); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { Failure(ex); }
    }
    private void Failure(Exception ex)
    {
        if (!IsDisposed) MessageBox.Show(this, ex is InvalidOperationException ? ex.Message : "无法完成核对，请检查规则、路径、签名或本地权限。", "操作未完成");
    }
    private async Task Work(Func<Task> action)
    {
        if (busy) return;
        busy = true; bar.Enabled = false;
        try { await action(); }
        catch (Exception e) when (e is not OutOfMemoryException) { Stop(); Failure(e); }
        finally
        {
            busy = false;
            if (IsDisposed) EndGuard();
            else { bar.Enabled = true; if (guard?.Cancelled == true) Stop(); }
        }
    }
    private void Review(StudyRule card, StudyRule? refreshFrom = null)
    {
        var old = targets.Find(t => t.Card?.Key == card.Key);
        string diff = old == null ? "新增" : "变更：" + string.Join("、", old.Card!.Diff(card)) + "\n" +
            ComponentPage.Delta(CardDelta.Compare(old.Card, card));
        var additions = card.Components.Where(c => old?.Card?.Components.Contains(c) != true).Select(c => "• " + c.File).ToArray();
        if (additions.Length > 0) diff += "\n" + string.Join("\n", additions.Take(8)) + (additions.Length > 8 ? "\n…" : "");
        if (!Yes($"{card.Name} · {card.Version}\n{card.Folder}\\{card.Main}\n签名者要求：{card.Publisher}\n{card.Components.Length} 个程序 / {card.Services.Length} 项服务声明\n{diff}\n\n请核对来源及候选主程序。将知识卡保存在当前账户，可回退一版。观察目标、需求与摘要按卡片版本隔离。卡片只用于观察，不会授权任何处置。")) return;
        bool check = old?.Row.Checked ?? false;
        if (busy || paused != null || timer.Enabled) throw new InvalidOperationException("请先停止观察再更新知识卡。");
        if (refreshFrom != null && (old?.Card != refreshFrom ||
            !card.Encode().SequenceEqual(StudyInventory.RefreshVersion(refreshFrom).Encode())))
            throw new InvalidOperationException("确认期间应用版本或知识卡已变化，未保存。请重新预览。");
        StudyLibrary.Save(card, check, old?.Card);
        if (old != null) Remove(old);
        var added = new Target(card.Name, card);
        Add(added, check);
        foreach (var t in targets.Where(t => t.Installed != null && Matched(t.Installed)).ToArray()) Remove(t);
        added.Row.Selected = true;
        added.Row.EnsureVisible();
        Render();
    }
    private async Task DiscoverNearby()
    {
        if (busy || timer.Enabled || paused != null || Current?.Card is not { } card)
        {
            message.Text = "请先停止抽样并选中一张只读卡。"; return;
        }
        using var stop = new CancellationTokenSource();
        void Cancel(object? sender, FormClosedEventArgs e) => stop.Cancel();
        FormClosed += Cancel;
        StudyRule? preview = null;
        try
        {
            await Work(async () =>
            {
                message.Text = "正在核对安装目录中的候选程序；不会运行程序或自动保存。";
                var draft = await Task.Run(() => StudyDiscovery.Nearby(card, StudyLibrary.Load(true).Select(x => x.Rule).ToArray(), stop.Token));
                if (IsDisposed) return;
                message.Text = $"发现 {draft.Options.Count} 个同签名候选。" + (draft.Partial ? "部分目录或文件未检查。" : "仅限本次搜索范围。");
                if (draft.Options.Count == 0) return;
                using var chooser = new Form { Text = "组件候选 · 仅供观察", StartPosition = FormStartPosition.CenterParent,
                    ClientSize = new Size(620, 420), Font = Font };
                var list = new CheckedListBox { Dock = DockStyle.Fill, CheckOnClick = true, HorizontalScrollbar = true };
                foreach (var option in draft.Options) list.Items.Add((option.Shared ? "[重叠，不能添加] " : "") + option.File +
                    "　/　" + ComponentPage.Purpose(option.Hints), false);
                list.ItemCheck += (_, e) => { if (draft.Options[e.Index].Shared) e.NewValue = CheckState.Unchecked; };
                var ok = new Button { Text = "预览所选项", Dock = DockStyle.Bottom, Height = 42, DialogResult = DialogResult.OK };
                chooser.Controls.AddRange([list, ok, new Label { Dock = DockStyle.Top, Height = 78, Text = message.Text +
                    "\n用途仅为文件版本资源关键词线索，同签名不证明归属。仅勾选已核实的辅助程序，作为待核对的后台角色，不授予清理权。" }]);
                if (chooser.ShowDialog(this) != DialogResult.OK || list.CheckedIndices.Count == 0) return;
                var next = draft.Preview(card, list.CheckedIndices.Cast<int>().ToArray());
                await Task.Run(() => StudyDiscovery.Recheck(card, next));
                preview = next;
            });
        }
        finally { FormClosed -= Cancel; }
        if (!IsDisposed && preview != null) Guard(() => Review(preview));
    }
    private void Import()
    {
        using var pick = new OpenFileDialog { Filter = "BTM 只读知识卡|*.btmcard", Multiselect = true, AddToRecent = false, DereferenceLinks = false };
        if (pick.ShowDialog(this) != DialogResult.OK) return;
        if (pick.FileNames.Length > 32) throw new InvalidOperationException("每次最多导入 32 张知识卡。");
        foreach (var file in pick.FileNames) Review(RulePicker.ReadCard(file));
    }
    private void Export()
    {
        var data = Card().Encode();
        using var pick = new SaveFileDialog { Filter = "BTM 只读知识卡|*.btmcard", AddToRecent = false, DefaultExt = "btmcard" };
        if (pick.ShowDialog(this) != DialogResult.OK) return;
        ShortcutStore.CheckDirectory(Path.GetDirectoryName(pick.FileName)!, false);
        if (!pick.FileName.EndsWith(".btmcard", StringComparison.OrdinalIgnoreCase) || pick.FileName.AsSpan(2).Contains(':')) throw new InvalidDataException();
        using var stream = new FileStream(pick.FileName, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        stream.Write(data);
    }
    private Task Sample() => Work(async () =>
    {
        if (paused != null) { message.Text = "已暂停，请按 F8 继续或停止本轮。"; return; }
        var active = Checked;
        if (guard != null && (!active.Any(t => t.Native) || guard.Cancelled)) { Stop(); return; }
        if (active.Length != 1 || active[0] != followOnce || guard != null || followOnce?.Arrival != null) followOnce = waitOnce = null;
        if (active.Length is 0 or > 16) { Stop(); message.Text = "请勾选 1 至 16 个授权应用或只读卡。"; return; }
        foreach (var t in targets.Where(t => !active.Contains(t))) t.NewSegment = true;
        foreach (var t in active)
        {
            if (IsDisposed) return;
            if (t.NewSegment) t.Disconnect();
            StudyPoint point;
            try { point = await Task.Run(() => t.Card != null ? StudyInventory.Read(t.Card) : StudyInventory.Read(profile!)); }
            catch (Exception e) when (e is not OutOfMemoryException) { point = new(DateTimeOffset.Now, [], false, null, null); }
            if (IsDisposed) return;
            t.Series.Add(point);
            if (t.Card != null && t.Series.Work.Current.Transition is not Turn.None)
                t.Series.Note(point.At, WorkPage.Transition(t.Series.Work.Current.Transition));
            if (t.Series.Run.Phase == RunPhase.Interrupted) t.Trace?.Break();
            else t.Trace?.Add(point);
            if (watched != null || Eligible(t)) WatchPoint(t, point);
            if (t.Arrival != null && (point.Version != (t.Card?.Version ?? profile?.Version) || string.IsNullOrWhiteSpace(point.Version) || point.Version == "未知"))
                FinishArrival(t, point.At, "版本变化或无法核实，未关联启动。");
            else if (t.Arrival?.Observe(point) is string evidence)
            {
                FinishArrival(t, point.At, evidence);
            }
            if (t.Native && guard is { } current)
            {
                try
                {
                    if (await Task.Run(() => current.Tick(point)))
                    {
                        t.Series.Note(DateTimeOffset.Now, "已按本次授权重新限制当前用户登录项，已回读");
                        EndGuard();
                    }
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    t.Series.Note(DateTimeOffset.Now, "限时维护已停止，请重新核对启动配置");
                    Stop();
                    if (!IsDisposed) Render();
                    return;
                }
                if (IsDisposed) return;
            }
            t.Row.SubItems[2].Text = point.Complete ? point.Processes.Length.ToString() : "待核验";
            t.Row.SubItems[3].Text = SizeText(point.Bytes);
        }
        Render();
        if (followOnce is { } target && ObservationPlan.EndSingleFollow(EffectiveGoal(target), target.Series.Run.Phase))
        {
            var empty = target.Series.Run.Finished;
            Stop();
            message.Text = empty ? "本次跟随结束 · 连续两次未见登记进程，已停止抽样。可从「应用」保存行为摘要。" :
                "本次跟随结束 · 稳定仅后台，按目标停止抽样，没有关闭任何组件。";
            return;
        }
        message.Text = $"{DateTime.Now:HH:mm:ss}  已检查 {active.Length} 项 · " + (followOnce != null ? $"跟随中 · {StudyReport.GoalName(EffectiveGoal(followOnce))} · 请照常使用，最长 30 分钟" : timer.Enabled ? "抽样中，可随时停止" : "单次检查完成");
    });
    private static string SizeText(long? bytes) => bytes is long value ? $"{value / 1048576d:F1} MiB" : "—";
    private void Render()
    {
        chart.Set(Current?.Series);
        if (Current is not { } t)
        {
            detail.Text = "应用中心\r\n\r\n从「应用」发现安装记录，或选择 Program Files 下已签名的程序生成只读知识卡。\r\n\r\n应用列表只代表本地记录。勾选需要观察的卡片，再开始抽样。\r\n\r\n不会读取输入、标题、播放内容或记录完整命令行。"; return;
        }
        if (t.Installed is { } app)
        {
            detail.Text = $"{app.Name} · {app.Version}\r\n\r\n卸载记录不等于有效安装。" + (app.Candidate == null ? "请选择已签名主程序生成候选。" : "可从应用菜单生成候选，图标不一定是主程序，请核对。"); return;
        }
        var s = t.Series;
        var lines = new List<string> { demo ? "模拟 · " + t.Name : t.Name, t.Native ? "应用内置清单 · 服务宿主不计入进程资源" : "只读知识卡 · 入口只统计本账户匹配的 Run 值", "" };
        if (t.Card is { } card)
        {
            var plan = ObservationPlan.For(card, ApplicationStudy.Describe(card, targets.Select(q => q.Card).OfType<StudyRule>(),
                s.Last, t.Saved, s.Behavior.Facts), EffectiveGoal(t));
            if (t == waitOnce) lines.Add("仅本次等待任务 · 不改变已保存目标，完成后可停止抽样。");
            if (plan.Guide == FieldGuide.Browser) lines.Add(BrowserStudyPage.Boundary);
            if (s.Last != null) lines.AddRange(WorkPage.Lines(s.Work.Current));
            lines.Add(plan.Question);
            lines.Add(plan.Boundary);
            lines.Add(plan.Next);
            if (t.Trace?.Inspect(card, targets.Select(q => q.Card).OfType<StudyRule>(), s.Last) is { } report)
            {
                lines.Add($"动态关系 · {report.Frames} 帧 · {report.Edges.Length} 组父子线索 · " +
                    (demo ? "查看「模拟动态档案」" : "详见「应用 → 查看行为档案与待核实项」"));
                if (report.AfterUse is { } after) lines.Add("用后后台核对（只读） · " + ComponentPage.AfterUse(after));
                foreach (var n in report.Nodes.Where(n => n.Behavior.Contains(ComponentBehavior.Outlasted)))
                    lines.Add($"{card.Components[n.Index - 1].Label}：主程序离开后原实例持续至少 5 秒，需保留并核对用途。");
            }
            lines.AddRange(card.Components.Select(c => $"应用 → {c.Label} · {c.File}"));
            lines.AddRange(card.Services.Select(v => "声明依赖 → " + v));
            foreach (var other in targets.Where(q => q != t && q.Card != null && q.Card.Shares(card))) lines.Add("⚠ 可能与 " + other.Name + " 共享组件，勿单独处置");
        }
        if (s.Last is { } p)
        {
            bool changed = !p.Complete || p.Version != (t.Card?.Version ?? profile?.Version) || string.IsNullOrWhiteSpace(p.Version) || p.Version == "未知";
            bool shared = t.Card is { } activeCard && targets.Any(q => q != t && q.Card != null && q.Card.Shares(activeCard));
            var facts = changed || t.Saved == null ? s.Behavior.Facts : t.Saved.Plus(s.Behavior.Facts);
            lines.Add(StudyReport.Live(s.Run));
            lines.Add("\n行为建议 · " + facts.Advice(changed, shared));
            lines.Add((t.Saved != null && !changed ? "已存与本轮 · " : "本轮 · ") + facts.Summary);
            if (p.Version != (t.Card?.Version ?? profile?.Version)) lines.Add("版本变化或未确认，需重新核对规则。");
            lines.Add($"\n{p.At.LocalDateTime:HH:mm:ss}  ·  启用入口 {p.Enabled?.ToString() ?? "未知"}  ·  私有内存 {SizeText(p.Bytes)}");
            lines.Add($"CPU {(s.Cpu is double cpu ? $"{cpu:F2}%" : "—")}  ·  仅后台累计 {s.Background:g}");
            lines.Add($"观测启动 {s.Starts} 次  ·  再现 {s.Returns} 次  ·  相对基线 {SizeText(s.Difference)}");
            lines.Add($"后台角色：{SizeText(p.BackgroundBytes)}  ·  CPU {(s.BackgroundCpu is double bg ? $"{bg:F2}%" : "—")}  ·  相对基线 {SizeText(p.BackgroundBytes - s.BaselineBackground)}");
            lines.Add("\n进程关系（同一快照的父子线索）");
            lines.AddRange(p.Graph());
            lines.Add("\n时间线 · 仅本窗口，最近 200 条");
            lines.AddRange(s.Events.Reverse());
        }
        if (s.Last == null) lines.AddRange(s.Events.Reverse());
        lines.Add("\n主程序：主要功能，隐藏窗口不表示已退出。\n托盘：可能负责通知或重开。后台：可能提供挂件、同步或守护；结束可能中断功能。服务声明不证明独占。\n抽样会漏掉短进程；启动来源仅为线索，用户标注不授予操作权。");
        detail.Text = string.Join("\n", lines).ReplaceLineEndings(Environment.NewLine);
    }
}

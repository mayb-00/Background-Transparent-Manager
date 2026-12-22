using BTM.Core;

namespace BTM.App;

internal sealed partial class HomeForm
{
    private void DrawRows(int x, int y, int w, int height)
    {
        bool book = page == 3;
        if (page is 1 or 3)
        {
            int width = Math.Min(340, w - 224);
            var find = new TextBox { Text = filter, PlaceholderText = "按应用名查找", AccessibleName = "按应用名筛选",
                BorderStyle = BorderStyle.FixedSingle, Font = Face(16), BackColor = Canvas, ForeColor = Ink };
            Place(body, find, x, y + 20, width, 32);
            void ApplyFilter() { filter = find.Text.Trim(); offset = 0; Draw(); }
            find.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; ApplyFilter(); } };
            ActionButton(body, "查找", x + width + 12, y + 18, 78, 30, ApplyFilter);
            ActionButton(body, "重置", x + width + 98, y + 18, 78, 30, () => Go(page), flat: true);
            y += 63;
        }
        var entries = items.Where(t => (!book || !t.Native) && t.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(t => t.Native).ThenByDescending(t => t.Attention).ToArray();
        int rowHeight = book ? 100 : height >= 700 ? 81 : 68;
        int count = Math.Max(1, (height - y - 95) / rowHeight);
        offset = Math.Clamp(offset, 0, Math.Max(0, entries.Length - count));
        Caption(body, book ? "应用图鉴" : page == 0 ? "我的应用" : "应用索引", x, y + 5, 180, 46, 24, Ink, false, Song);
        if (page == 0) ActionButton(body, "全部应用   ↗", x + w - 112, y + 10, 112, 34, () => Go(1), flat: true);
        else ActionButton(body, demo ? "模拟时间线" : "添加 / 导入", x + w - 112, y + 10, 112, 34, () => OpenCenter(null));
        if (entries.Length > count)
        {
            ActionButton(body, "‹", x + w - 295, y + 11, 33, 32, () => { offset -= count; Draw(); }).Enabled = offset > 0;
            Caption(body, $"{offset + 1}–{Math.Min(entries.Length, offset + count)} / {entries.Length}", x + w - 256, y + 11, 101, 32, 12, Muted);
            ActionButton(body, "›", x + w - 154, y + 11, 33, 32, () => { offset += count; Draw(); }).Enabled = offset + count < entries.Length;
        }
        y += 55;
        if (entries.Length == 0)
        {
            Caption(body, loading ? "正在检查…" : failed ? "请刷新重试。" : filter.Length > 0 ? "没有匹配的应用。" :
                "还没有知识卡。在应用中心的「应用」菜单选择已签名程序或导入卡片。", x, y, w, 58, 14, Muted);
            if (!demo)
            {
                ActionButton(body, "应用中心", x, y + 64, 120, 36, () => OpenCenter(null), true);
                ActionButton(body, "体验离线演示", x + 130, y + 64, 142, 36, () => new HomeForm(true).Show(this));
                ActionButton(body, "使用指引", x + 284, y + 64, 120, 36, Guide);
            }
            return;
        }
        for (int i = offset; i < Math.Min(entries.Length, offset + count); i++)
        {
            DrawRow(entries[i], i, book, x, y, w, rowHeight);
            y += rowHeight;
        }
        RuleLine(body, x, y, w);
        string note = book ? "图注    /    只读知识卡按版本累计，建议不授予任何处置权限。" :
            page == 0 ? "图注    /    叶、侧芽、根系对应主程序、托盘和后台。内存为已核验进程的私有内存。" :
            "图注    /    斜线为运行中，疏线为仅后台，空圈为未运行，虚线为待核对。";
        Caption(body, note, x, y + 3, w, 34, 12, Muted);
    }

    private void DrawRow(HomeItem t, int index, bool book, int x, int y, int w, int h)
    {
        bool compact = w < 740;
        var row = new Panel { BackColor = t.Key == selected ? Mint : Canvas };
        Place(body, row, x, y, w, h);
        RuleLine(row, 0, 0, w);
        int top = book ? 8 : (h - 51) / 2;
        int left = compact ? 40 : 88, right = w - (compact ? 160 : 188);
        int stateX = right * 46 / 100, bytesX = stateX + (right - stateX) / 2;
        Caption(row, $"{index + 1:00}", 1, top, 36, 50, 14, Muted, false, Mono);
        Color color = t.Changed ? Amber : t.Point?.State == RuntimeState.Absent ? Muted : Accent;
        if (!compact) Place(row, new RoleMark(t.Point?.State ?? RuntimeState.Uncertain) { ForeColor = color, AccessibleName = t.Status }, 42, top + 12, 27, 27);
        Caption(row, t.Name, left, top, stateX - left - 4, 26, 16, Ink, true);
        string kind = demo ? "模拟应用" : t.Native ? LabProfile.Current == null ? "默认只读规则" : "内置规则" : "只读知识卡";
        Caption(row, book ? $"版本 {t.Version}" : kind, left, top + 26, stateX - left - 4, 23, 12, Muted);
        Caption(row, book ? $"归零 {t.Facts.Empty} 次" : t.Status, stateX, top, bytesX - stateX, 26, 14, color);
        Caption(row, book ? $"留后台 {t.Facts.Background} 次" : t.Point is { Complete: true } point ? $"{point.Processes.Length} 个进程" : "样本不完整",
            stateX, top + 26, bytesX - stateX, 23, 12, Muted);
        Caption(row, book ? $"后台再现 {t.Facts.Returns} 次" : t.Point?.Bytes is long n ? $"{n / 1048576d:F1} MiB" : "—",
            bytesX, top, right - bytesX - 2, 26, 14, Ink, false, book ? Ui : Mono);
        string hint = t.Native ? t.Advice : t.Shared ? "共享依赖" : t.Changed ? "需复核" : book ? $"缺测 {t.Facts.Gaps} 次" : "私有内存";
        Caption(row, hint, bytesX, top + 26, right - bytesX - 2, 23, 12, t.Attention ? Amber : Muted);
        if (book) Caption(row, t.Advice, left, 59, w - left - 6, 32, 14, t.Attention ? Amber : Accent);
        int bw = compact ? 64 : 78;
        var more = ActionButton(row, "详情", right, top + 8, bw, 35, () => { selected = t.Key; reading = t; components = false; Draw(); });
        more.AccessibleName = t.Name + " 详情";
        Button action;
        if (t.Native)
        {
            action = ActionButton(row, "启动", right + bw + 10, top + 8, w - right - bw - 10, 35, () => Launch(t), true);
            action.Enabled = !loading && t.Dashboard is { CanLaunch: true, Session: SessionHint.None } && LabProfile.Current?.LaunchId != null;
        }
        else
        {
            action = ActionButton(row, demo ? "看趋势" : "跟随使用", right + bw + 10, top + 8, w - right - bw - 10, 35, () => OpenCenter(t, true), true);
            action.Enabled = !loading;
        }
        action.AccessibleName = t.Name + " " + action.Text;
    }

    private void DrawPlate(HomeItem t, int x, int y, int w, int height)
    {
        ActionButton(body, "‹  返回列表", x, y + 16, 113, 34, Back);
        ActionButton(body, components ? "返回摘要" : "进程分组", x + 125, y + 16, 106, 34, () => { components = !components; Draw(); });
        if (t.Native) ActionButton(body, "管理详情", x + w - 120, y + 16, 120, 34, OpenDetails, true).Enabled = !loading;
        else
        {
            ActionButton(body, "进程关系与时间线", x + w - 284, y + 16, 158, 34, () => OpenCenter(t)).Enabled = !loading;
            ActionButton(body, demo ? "模拟趋势" : "跟随使用", x + w - 116, y + 16, 116, 34, () => OpenCenter(t, true), true).Enabled = !loading;
        }
        y += 62;
        int h = Math.Clamp(height - 465, 158, 250), mid = y + h / 2, left = w * 53 / 100;
        Anatomy(RolePlate.From([t.Point]), x + w, y, w - left, h);
        Caption(body, t.Native ? "应用剖面    /    内置规则" : "应用剖面    /    只读知识卡", x, mid - 74, left, 24, 13, Accent);
        Caption(body, t.Name, x, mid - 48, left, 49, 31, Ink, false, Song);
        Caption(body, $"{t.Status}   ·   登记版本 {t.Version}", x, mid + 4, left, 28, 14, t.Changed ? Amber : Accent);
        Caption(body, t.Point is { Complete: true } point ? $"{point.Processes.Length} 个进程   ·   私有内存 {point.Bytes / 1048576d:F1} MiB" : "未能核对完整样本", x, mid + 36, left, 30, 14, Muted);
        y += h;
        RuleLine(body, x, y, w);
        if (components)
        {
            DrawGroups(t, x, y, w, height - y);
            return;
        }
        if (t.Card is { } card)
        {
            Caption(body, "组件索引", x, y + 8, 170, 38, 22, Ink, false, Song);
            Caption(body, $"{card.Components.Length} 个登记程序   ·   {card.Services.Length} 项服务声明   ·   后台角色 {Memory(t.Point)}", x + 162, y + 10, w - 162, 33, 13, Muted);
            Caption(body, $"{card.Publisher}   /   {card.Main}   /   " + string.Join("、", card.Components.Select(c => c.Label)), x, y + 49, w, 34, 14, Muted);
            RuleLine(body, x, y + 95, w);
            Caption(body, demo ? "模拟行为摘要" : "本版行为摘要", x, y + 103, w - 175, 38, 22, Ink, false, Song);
            ActionButton(body, "行为档案与建议", x + w - 158, y + 103, 158, 36, () =>
            {
                var goal = demo ? UsageGoal.Observe : StudyLibrary.Goal(card);
                StudyReport.Display(this, "行为档案 · 只读", StudyReport.Describe(card,
                    items.Select(item => item.Card).OfType<StudyRule>(), t.Point, t.Facts, null, goal, demo));
            }).Enabled = !loading;
            Caption(body, t.Facts.Summary, x, y + 147, w, 38, 14, Ink);
            Caption(body, t.Advice, x, y + 190, w, 32, 15, t.Attention ? Amber : Accent, true);
            Caption(body, "只读建议不改变权限。按版本累计需在应用中心选择「应用 → 保存本轮行为摘要」。", x, y + 233, w, 46, 13, Muted);
        }
        else
        {
            Caption(body, "启动配置", x, y + 17, w, 38, 23, Ink, false, Song);
            Caption(body, t.Advice, x, y + 62, w, 37, 16, t.Attention ? Amber : Accent, true);
            Caption(body, $"后台角色私有内存    {Memory(t.Point)}", x, y + 111, w, 30, 14, Muted);
            Caption(body, "运行与启动限制是两种状态。查看组件、受管启动、退出偏好与恢复检查，请打开管理详情。", x, y + 150, w, 59, 14, Muted);
            ActionButton(body, "最近活动", x, y + 220, 120, 35, () => Go(2));
        }
        static string Memory(StudyPoint? point) => point?.BackgroundBytes is long bytes ? $"{bytes / 1048576d:F1} MiB" : "—";
    }

    private void DrawGroups(HomeItem item, int x, int y, int w, int height)
    {
        Caption(body, "进程分组", x, y + 6, 145, 40, 22, Ink, false, Song);
        Caption(body, "同一快照，按登记角色与标签汇总，不推断父子关系。", x + 151, y + 7, w - 151, 38, 13, Muted);
        if (item.Point is not { Complete: true, Processes.Length: > 0 } point)
        {
            Caption(body, item.Point?.Complete == true ? "本次未见登记进程。" : "本次样本不完整，无法分组。", x, y + 58, w, 38, 15, Muted);
            return;
        }
        var list = new ListView { View = View.Details, HeaderStyle = ColumnHeaderStyle.Nonclickable,
            FullRowSelect = true, BackColor = Canvas, ForeColor = Ink, Font = Face(14),
            BorderStyle = BorderStyle.None, AccessibleName = "快照进程分组" };
        list.Columns.Add("角色", Px(106));
        list.Columns.Add("组件标签", Px(w - 410));
        list.Columns.Add("进程数", Px(98));
        list.Columns.Add("私有内存", Px(150));
        foreach (var group in point.Processes.GroupBy(p => (p.Role, p.Label)).OrderBy(g => g.Key.Role))
        {
            var row = list.Items.Add(group.Key.Role switch { Role.Main => "主程序", Role.Tray => "托盘", _ => "后台" });
            row.SubItems.Add(group.Key.Label);
            row.SubItems.Add(group.Count().ToString());
            row.SubItems.Add($"{group.Sum(p => p.PrivateBytes) / 1048576d:F1} MiB");
        }
        Place(body, list, x, y + 57, w, height - 80);
    }

    private bool checking;
    private async Task Precheck()
    {
        if (checking || demo || IsDisposed) return;
        checking = true;
        Draw();
        try
        {
            var report = await Task.Run(Readiness.Inspect);
            if (!IsDisposed) StudyReport.Display(this, "自检、迁移与移除前核对 · 只读", report.Report());
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            if (!IsDisposed) Warn("自检未完成，请保留原部署和恢复包。");
        }
        finally { checking = false; if (!IsDisposed) Draw(); }
    }
    private void Guide() => StudyReport.Display(this, "使用指引 · 不修改设置", string.Join(Environment.NewLine,
        "第一步　了解应用", "在应用中心查看离线演示。选择已签名主程序生成候选，并核对版本、路径和签名者。", "",
        "第二步　观察一次正常使用", "选中卡片，从观察菜单选择从空闲开始跟随。看到就绪后，通过原来的方式打开应用。",
        "没有启动拦截，也没有自动清理。可随时停止抽样。", "",
        "第三步　看懂结果", "应用列表 → 详情 → 行为档案与建议。快照不能证明意图，未知时先核对。",
        "应用中心 → 跟随目标，可选择保持可用、等待任务或核对用后后台。只影响单卡跟随停止时机。", "",
        "管理和恢复", "只有授权构建具备管理能力。暂停使用管家可停止当前观察，不等于解除已有自启限制。",
        "需要迁移或卸载时，先做只读自检，保留原授权版与恢复包。"));
    private void DrawSettings(int x, int y, int w)
    {
        var native = items.FirstOrDefault(t => t.Native);
        Caption(body, "安静模式", x, y + 23, w - 180, 44, 26, Ink, false, Song);
        if (!demo && LabProfile.Current is { Host: not null, LaunchId: not null } profile && native != null)
            ActionButton(body, native.Quiet ? "撤回安静模式" : "设置安静模式", x + w - 156, y + 28, 156, 37, async () => await Configure(profile), true).Enabled = !configuring && !loading;
        Caption(body, native == null ? "仅内置授权应用可用。只读卡不会接管应用或关闭进程。" :
            $"{native.Name}   ·   " + (native.Quiet ? "已有偏好，启动时复核有效范围" : "未设置"), x, y + 78, w, 28, 15, Accent, true);
        Caption(body, "相同条件下从受管快捷方式或管家直接启动。正常退出后等待自然结束，仍在运行的组件保留。", x, y + 116, w, 50, 14, Muted);
        RuleLine(body, x, y + 196, w);
        Caption(body, "启动方式与权限", x, y + 219, w, 38, 24, Ink, false, Song);
        Caption(body, "受管应用：从首页启动，或在管理详情中创建个人桌面和开始菜单快捷方式。\n只读应用：选择「跟随使用」后照常打开软件。仅观察本次使用，不修改原快捷方式。", x, y + 270, w, 79, 14, Muted);
        ActionButton(body, "管理详情", x, y + 364, 122, 36, OpenDetails).Enabled = demo || native != null || HasRule();
        ActionButton(body, "使用指引", x + w - 291, y + 364, 105, 36, Guide);
        if (!demo) ActionButton(body, checking ? "核对中…" : "自检与恢复指引", x + w - 175, y + 364, 175, 36,
            async () => await Precheck()).Enabled = !checking;
        if (!demo && LabProfile.Current == null) ActionButton(body, "打开只读规则…", x + 136, y + 364, 155, 36, () => { var r = RulePicker.Choose(this); if (r != null) OpenDetails(r); });
    }

    private void DrawActivity(int x, int y, int w, int h)
    {
        var sessions = items.FirstOrDefault(t => t.Native)?.Dashboard?.History ?? [];
        Caption(body, "最近受管会话", x, y + 17, w - 195, 40, 24, Ink, false, Song);
        ActionButton(body, "观察进程与资源  ↗", x + w - 175, y + 19, 175, 35, () => OpenCenter(null));
        y += 76;
        if (demo)
        {
            Caption(body, "模拟时间线   /   示例播放器    ·    相对本轮开始", x, y, w, 36, 14, Muted);
            y += 44;
            var origin = StudyExample.Samples(0)[0].At;
            RuntimeState? previous = null;
            foreach (var point in StudyExample.Samples(0))
            {
                if (previous == point.State) continue;
                previous = point.State;
                RuleLine(body, x, y, w);
                Caption(body, (point.At - origin).ToString(@"mm\:ss"), x, y, 100, 54, 15, Seal, false, Mono);
                Caption(body, point.State switch { RuntimeState.Visible => "出现主窗口", RuntimeState.Background => "仅剩缓存组件", _ => "未见登记进程" }, x + 115, y, w - 270, 54, 15, Ink);
                Caption(body, $"{point.Processes.Length} 个进程", x + w - 120, y, 120, 54, 14, Muted);
                y += 55;
            }
            return;
        }
        if (sessions.Length == 0) Caption(body, "暂无本机受管会话。只读应用的抽样时间线位于应用中心，不会自动写入历史。", x, y, w, 64, 14, Muted);
        int count = Math.Max(1, (h - y - 52) / 66);
        foreach (var s in sessions.Take(count))
        {
            RuleLine(body, x, y, w);
            Caption(body, s.Last.LocalDateTime.ToString("MM-dd  HH:mm"), x, y, 140, 60, 15, Muted, false, Mono);
            string result = s.Result switch
            {
                SessionResult.Verified or SessionResult.Remaining => $"处理 {s.Cleaned} 项，复查剩余 {s.Remaining} 项",
                SessionResult.Excluded => "仅剩已排除的组件",
                SessionResult.Kept => "本次选择保留",
                SessionResult.AutoKept => "按偏好保留",
                SessionResult.Unconfirmed => "未确认，不处理",
                SessionResult.Incomplete => "进行中或记录不完整",
                _ => "观察中止或状态变化，请查详情"
            };
            Caption(body, result, x + 146, y, w - 300, 60, 15, Ink);
            Caption(body, $"强制请求 {s.ForceRequests} 次", x + w - 145, y, 145, 60, 13, s.ForceRequests > 0 ? Amber : Muted);
            y += 66;
        }
        if (sessions.Length > 0) ActionButton(body, "查看完整活动", x, y, 150, 34, () => { OpenDetails(); if (detail is MainForm form) form.ShowHistory(); });
    }
}

using BTM.Core;
using System.Diagnostics;

namespace BTM.App;

internal sealed class HomeForm : Form
{
    private static readonly Color Canvas = Color.FromArgb(243, 246, 249), Ink = Color.FromArgb(21, 46, 60),
        Muted = Color.FromArgb(80, 102, 118), Accent = Color.FromArgb(0, 105, 99), Mint = Color.FromArgb(218, 243, 237),
        Amber = Color.FromArgb(149, 82, 14), Fog = Color.FromArgb(232, 239, 247);
    private readonly bool demo;
    private readonly Panel rail = new() { BackColor = Color.White }, body = new() { BackColor = Canvas };
    private readonly CancellationTokenSource lifetime = new();
    private readonly Dictionary<(string, int, bool), Font> fonts = new();
    private readonly ToolTip tips = new();
    private static readonly string[] Sections = ["总览", "应用列表", "后台活动", "行为知识库", "启动与退出"];
    private static readonly string[] Symbols = ["\uE80F", "\uECAA", "\uE9D9", "\uE736", "\uE713"];
    private HomeItem[] items = [];
    private string? selected;
    private int page, offset;
    private HomeItem? reading;
    private bool loading, configuring, closed;
    private string filter = "";
    private string freshness = "准备检查";
    private Form? detail;
    private StudyCenter? center;
    private readonly System.Windows.Forms.Timer resize = new() { Interval = 120 };
    private int Px(int n) => (int)Math.Round(n * DeviceDpi / 96d);
    private int Logical(int n) => (int)Math.Round(n * 96d / DeviceDpi);
    private Font Face(int size, bool bold = false, string family = "Microsoft YaHei UI")
    {
        var key = (family, Px(size), bold);
        if (!fonts.TryGetValue(key, out var font)) fonts[key] = font = new Font(family, key.Item2, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        return font;
    }
    internal HomeForm(bool example)
    {
        demo = example;
        Text = $"后台透明管家   {Application.ProductVersion.Split('+')[0]}" + (demo ? "   ·   离线演示" : "");
        Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = KeyPreview = true; BackColor = Canvas;
        Controls.AddRange([body, rail]);
        var work = Screen.PrimaryScreen?.WorkingArea ?? SystemInformation.WorkingArea;
        MinimumSize = new(Math.Min(Px(848), work.Width), Math.Min(Px(602), work.Height));
        Size = new(Math.Min(Px(1168), work.Width), Math.Min(Px(808), work.Height));
        Shown += async (_, _) => await Reload();
        resize.Tick += (_, _) => { resize.Stop(); Draw(); };
        SizeChanged += (_, _) => { if (WindowState != FormWindowState.Minimized) { resize.Stop(); resize.Start(); } };
        DpiChanged += (_, _) => resize.Start();
        KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.F5) { e.Handled = true; await Reload(); }
            if (e.Control && e.KeyCode == Keys.M) { e.Handled = true; OpenCenter(null); }
        };
        FormClosing += (_, e) =>
        {
            if (detail is { IsDisposed: false })
            {
                detail.Close(); if (!detail.IsDisposed) { e.Cancel = true; return; }
            }
            if (center is { IsDisposed: false }) center.Close();
        };
        Disposed += (_, _) => { if (closed) return; closed = true; lifetime.Cancel(); resize.Dispose(); tips.Dispose(); foreach (var f in fonts.Values) f.Dispose(); lifetime.Dispose(); };
    }
    private async Task Reload()
    {
        if (loading || IsDisposed) return;
        loading = true; freshness = "正在核对…"; Draw();
        var token = lifetime.Token;
        try
        {
            var data = await Task.Run(() => HomeData.Read(demo, token), token);
            if (IsDisposed) return;
            items = data;
            if (reading != null) reading = items.FirstOrDefault(t => t.Key == reading.Key);
            freshness = demo ? "模拟数据 · 未扫描本机" : $"{DateTime.Now:HH:mm:ss} 快照 · F5 更新";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { items = []; freshness = "读取失败 · 请重新检查"; }
        finally { loading = false; if (!IsDisposed) Draw(); }
    }
    private void Place(Control parent, Control c, int x, int y, int w, int h)
    {
        c.SetBounds(Px(x), Px(y), Px(Math.Max(1, w)), Px(Math.Max(1, h))); parent.Controls.Add(c);
    }
    private void Caption(Control p, string text, int x, int y, int w, int h, int size, Color color, bool bold = false, string? symbol = null)
    {
        var label = new Label
        {
            AutoEllipsis = true,
            UseMnemonic = false,
            BackColor = Color.Transparent,
            ForeColor = color,
            Font = Face(size, bold, symbol ?? "Microsoft YaHei UI"),
            Text = text,
            TextAlign = ContentAlignment.MiddleLeft
        };
        Place(p, label, x, y, w, h);
    }
    private Button ActionButton(Control p, string text, int x, int y, int w, int h, Action run, bool primary = false)
    {
        var b = new Button
        {
            Text = text,
            Font = Face(13, true),
            FlatStyle = FlatStyle.Flat,
            Cursor = Cursors.Hand,
            UseMnemonic = false,
            BackColor = primary ? Accent : Fog,
            ForeColor = primary ? Color.White : Ink,
            UseVisualStyleBackColor = false
        };
        b.FlatAppearance.BorderSize = 0;
        b.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(0, 85, 82) : Color.FromArgb(207, 231, 230);
        b.Click += (_, _) => { try { run(); } catch (Exception e) when (e is not OutOfMemoryException) { Warn("无法打开此功能，请核对当前版本和本机配置。"); } };
        Place(p, b, x, y, w, h); return b;
    }
    private ShellTile Tile(Control p, int x, int y, int w, int h, Color? fill = null)
    {
        var tile = new ShellTile { Fill = fill ?? Color.White, BackColor = p.BackColor };
        Place(p, tile, x, y, w, h); return tile;
    }
    private static void Clear(Panel p) { while (p.Controls.Count != 0) p.Controls[0].Dispose(); }
    private void Go(int index) { page = index; offset = 0; filter = ""; reading = null; Draw(); }
    private void Draw()
    {
        if (IsDisposed || WindowState == FormWindowState.Minimized) return;
        rail.SuspendLayout(); body.SuspendLayout(); tips.RemoveAll(); Clear(rail); Clear(body);
        int width = Logical(ClientSize.Width), height = Logical(ClientSize.Height), side = width >= 1040 ? 196 : 154;
        rail.SetBounds(0, 0, Px(side), ClientSize.Height); body.SetBounds(Px(side), 0, ClientSize.Width - Px(side), ClientSize.Height);
        int pad = width >= 1040 ? 30 : 18, w = width - side - pad * 2;
        var logo = Tile(rail, 16, 23, 38, 38, Accent);
        Caption(logo, "\uE8D4", 8, 0, 29, 38, 22, Color.White, false, "Segoe Fluent Icons");
        Caption(rail, "BTM", 64, 17, side - 70, 29, 21, Ink, true);
        Caption(rail, "后台透明管家", 64, 44, side - 66, 21, 12, Muted);
        for (int i = 0; i < Sections.Length; i++)
        {
            int n = i, top = 102 + i * 51;
            var nav = ActionButton(rail, "          " + Sections[i], 10, top, side - 20, 43, () => Go(n));
            nav.TextAlign = ContentAlignment.MiddleLeft; nav.AccessibleName = Sections[i];
            nav.BackColor = page == i ? Mint : Color.White; nav.ForeColor = page == i ? Accent : Muted;
            nav.Paint += (_, e) => TextRenderer.DrawText(e.Graphics, Symbols[n], Face(17, false, "Segoe Fluent Icons"), new Point(Px(11), Px(11)), nav.ForeColor, TextFormatFlags.NoPadding);
        }
        if (!demo && height >= 535) ActionButton(rail, "跟随已勾选项", 14, height - 152, side - 28, 36, () => OpenCenter(null, true));
        ActionButton(rail, "应用中心   ↗", 14, height - 108, side - 28, 36, () => OpenCenter(null));
        Caption(rail, demo ? "离线演示" : "本机模式   ·   按需运行", 18, height - 58, side - 24, 28, 12, Muted);
        Caption(body, Sections[page], pad, 17, w - 290, 42, 25, Ink, true);
        Caption(body, freshness, pad + w - 276, 24, 191, 30, 13, Muted);
        ActionButton(body, "刷新", pad + w - 76, 22, 76, 34, async () => await Reload()).Enabled = !loading;
        int topY = 76;
        if (reading is { Card: not null } open)
        {
            DrawCard(open, pad, topY, w);
            body.ResumeLayout(); rail.ResumeLayout();
            return;
        }
        if (page == 0)
        {
            int heroH = height >= 670 ? 156 : 112;
            var hero = new HomeArt(); Place(body, hero, pad, topY, w, heroH);
            int active = items.Count(t => t.Point is { Complete: true, Processes.Length: > 0 });
            int bg = items.Count(t => t.Point?.State == RuntimeState.Background);
            int unknown = items.Count(t => t.Point is not { Complete: true });
            Caption(hero, demo ? "演示空间    /    虚构样本" : "本机快照    /    已登记应用", 24, 10, w * 2 / 3, 24, 13, Color.FromArgb(173, 227, 216), true);
            string headline = loading ? "正在读取应用状态" : items.Length == 0 ? "从添加第一款应用开始" : $"{active} 款运行中，{bg} 款仅在后台";
            Caption(hero, headline, 24, heroH / 2 - 24, w * 2 / 3 - 14, 48, w >= 780 ? 28 : 22, Color.White, true);
            Caption(hero, unknown > 0 ? $"{unknown} 款尚未核实，不计入运行统计" : "只在需要时检查，不安装常驻服务", 24, heroH - 40, w * 2 / 3, 27, 14, Color.FromArgb(213, 234, 236));
            topY += heroH + 14;
            int col = (w - 24) / 3;
            var unique = items.Where(t => t.Point?.Complete == true).SelectMany(t => t.Point!.Processes).DistinctBy(p => (p.Id, p.Created)).ToArray();
            string[] headings = ["已登记应用", "已核验进程", "私有内存合计"];
            string[] amounts = [items.Length.ToString(), unique.Length.ToString(), $"{unique.Sum(p => p.PrivateBytes) / 1048576d:F1} MiB"];
            for (int i = 0; i < 3; i++)
            {
                var tile = Tile(body, pad + i * (col + 12), topY, i == 2 ? w - 2 * (col + 12) : col, 78);
                Caption(tile, headings[i], 16, 7, col - 25, 24, 13, Muted);
                Caption(tile, loading || i > 0 && items.Length == unknown ? "—" : amounts[i], 16, 29, col - 18, 39, 21, i == 2 ? Accent : Ink, true);
            }
            topY += 94;
        }
        if (page == 4) DrawSettings(pad, topY, w);
        else if (page == 2) DrawActivity(pad, topY, w, height);
        else DrawRows(pad, topY, w, height);
        body.ResumeLayout(); rail.ResumeLayout();
    }
    private void DrawRows(int x, int y, int w, int height)
    {
        bool compact = w < 780;
        if (page is 1 or 3)
        {
            var find = new TextBox { Text = filter, PlaceholderText = "输入应用名，按 Enter 查找", AccessibleName = "按应用名筛选", BorderStyle = BorderStyle.FixedSingle, Font = Face(15) };
            Place(body, find, x, y, Math.Min(340, w - 224), 34);
            void ApplyFilter() { filter = find.Text.Trim(); offset = 0; Draw(); }
            find.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; ApplyFilter(); } };
            ActionButton(body, "查找", x + Math.Min(340, w - 224) + 10, y, 78, 30, ApplyFilter);
            ActionButton(body, "重置", x + Math.Min(340, w - 224) + 96, y, 78, 30, () => Go(page));
            y += 46;
        }
        var entries = items.Where(t => (page != 3 || !t.Native) && t.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)).OrderByDescending(t => t.Native).ThenByDescending(t => t.Attention).ToArray();
        int rowH = page == 3 ? 94 : 74;
        int count = Math.Max(1, (height - y - 52) / rowH);
        offset = Math.Clamp(offset, 0, Math.Max(0, entries.Length - count));
        Caption(body, page == 3 ? "知识卡与建议" : "我的应用", x, y, 140, 36, 17, Ink, true);
        ActionButton(body, demo ? "模拟时间线" : "添加 / 导入", x + w - 112, y, 112, 32, () => OpenCenter(null));
        if (entries.Length > count)
        {
            ActionButton(body, "‹", x + w - 272, y, 33, 32, () => { offset -= count; Draw(); }).Enabled = offset > 0;
            Caption(body, $"{offset + 1}–{Math.Min(entries.Length, offset + count)} / {entries.Length}", x + w - 231, y, 80, 32, 12, Muted);
            ActionButton(body, "›", x + w - 157, y, 33, 32, () => { offset += count; Draw(); }).Enabled = offset + count < entries.Length;
        }
        y += 46;
        if (entries.Length == 0)
        {
            Caption(body, loading ? "正在检查…" : filter.Length > 0 ? "没有匹配的应用。" : "还没有知识卡。请在应用中心的「应用」菜单中选择已签名程序或导入卡片。", x, y, w, 58, 14, Muted);
            if (!demo) ActionButton(body, "体验离线演示", x, y + 70, 142, 38, () => new HomeForm(true).Show(this));
        }
        foreach (var t in entries.Skip(offset).Take(count))
        {
            var row = Tile(body, x, y, w, rowH - 8, t.Key == selected ? Color.FromArgb(232, 247, 244) : Color.White);
            int nameW = compact ? 154 : 202, start = 18 + nameW;
            int left = compact ? 18 : 68;
            if (!compact)
            {
                var badge = Tile(row, 15, 14, 38, 38, t.Native ? Mint : t.Point?.State == RuntimeState.Background ? Color.FromArgb(255, 238, 213) : Fog);
                badge.BackColor = row.Fill;
                var glyph = t.Native ? "\uE73E" : t.Point?.State switch { RuntimeState.Background => "\uE753", RuntimeState.Absent => "\uE8A5", _ => "\uE7F4" };
                Caption(badge, glyph, 8, 0, 28, 38, 19, t.Native ? Accent : Muted, false, "Segoe Fluent Icons");
            }
            Caption(row, t.Name, left, 7, nameW - left + 12, 26, 15, Ink, true);
            Caption(row, page == 3 ? $"版本 {t.Version}" : demo ? "模拟应用" : t.Native ? LabProfile.Current == null ? "默认只读规则" : "内置管理规则" : "只读知识卡", left, 33, nameW - left + 12, 23, 12, Muted);
            Caption(row, page == 3 ? $"归零 {t.Facts.Empty} 次" : t.Status, start, 7, 118, 26, 14, t.Changed ? Amber : Accent, true);
            Caption(row, page == 3 ? $"留后台 {t.Facts.Background} 次" : t.Point is { Complete: true } p ? $"{p.Processes.Length} 个进程" : "样本不完整", start, 33, 116, 23, 12, Muted);
            int right = w - (compact ? 184 : 218);
            Caption(row, page == 3 ? $"后台再现 {t.Facts.Returns} 次" : t.Point?.Bytes is long n ? $"{n / 1048576d:F1} MiB" : "—", start + 116, 7, right - start - 120, 26, 14, Ink, true);
            var hint = new Label
            {
                Text = t.Native ? t.Advice : t.Shared ? "共享依赖" : t.Changed ? "需复核" : page == 3 ? $"缺测 {t.Facts.Gaps} 次" : "私有内存",
                ForeColor = t.Attention ? Amber : Muted,
                BackColor = Color.Transparent,
                Font = Face(12),
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true,
                UseMnemonic = false
            };
            Place(row, hint, start + 116, 33, right - start - 120, 23); tips.SetToolTip(hint, t.Advice);
            if (page == 3) Caption(row, t.Advice, 18, 56, w - 34, 24, 13, t.Attention ? Amber : Accent);
            int bw = compact ? 77 : 91;
            ActionButton(row, "详情", right, 15, bw, 35, () => { selected = t.Key; if (t.Native) OpenDetails(); else { reading = t; Draw(); } });
            if (t.Native)
                ActionButton(row, "启动", right + bw + 8, 15, bw, 35, () => Launch(t), true).Enabled = !loading && t.Dashboard is { CanLaunch: true, Session: SessionHint.None } && LabProfile.Current?.LaunchId != null;
            else ActionButton(row, demo ? "看趋势" : "跟随使用", right + bw + 8, 15, bw, 35, () => OpenCenter(t, true), true).Enabled = !loading;
            y += rowH;
        }
    }
    private void DrawCard(HomeItem t, int x, int y, int w)
    {
        var card = t.Card!;
        ActionButton(body, "‹  返回列表", x, y, 113, 34, () => { reading = null; Draw(); });
        ActionButton(body, "进程关系与时间线", x + w - 284, y, 158, 34, () => OpenCenter(t));
        ActionButton(body, demo ? "模拟趋势" : "跟随使用", x + w - 116, y, 116, 34, () => OpenCenter(t, true), true);
        var tile = Tile(body, x, y + 52, w, 153);
        Caption(tile, t.Name, 20, 12, w - 210, 38, 22, Ink, true);
        Caption(tile, t.Status, w - 157, 12, 137, 38, 16, t.Changed ? Amber : Accent, true);
        Caption(tile, (demo ? "模拟数据" : "只读知识卡") + $"   /   {card.Publisher}   /   版本 {card.Version}", 20, 54, w - 40, 27, 14, Muted);
        Caption(tile, $"{card.Components.Length} 个登记程序    ·    {card.Services.Length} 项服务声明    ·    {card.Main}", 20, 86, w - 40, 25, 13, Muted);
        Caption(tile, t.Point is { Complete: true } p ? $"{p.Processes.Length} 个进程    ·    私有内存 {p.Bytes / 1048576d:F1} MiB    ·    后台角色 {p.BackgroundBytes / 1048576d:F1} MiB" : "无法核对完整样本", 20, 115, w - 40, 26, 13, Ink, true);
        var info = Tile(body, x, y + 220, w, 165);
        Caption(info, demo ? "模拟行为摘要" : "此版本保存的行为摘要", 20, 12, w - 40, 32, 16, Ink, true);
        Caption(info, t.Facts.Summary, 20, 46, w - 40, 42, 13, Muted);
        Caption(info, t.Advice, 20, 89, w - 40, 27, 15, t.Attention ? Amber : Accent, true);
        Caption(info, "建议不改变权限。只读观察不会结束进程或修改应用配置。", 20, 122, w - 40, 26, 13, Muted);
        Caption(body, "在应用中心选择「应用 → 保存本轮行为摘要」，即可按版本累计观察结果。", x, y + 399, w, 45, 13, Muted);
    }
    private void DrawSettings(int x, int y, int w)
    {
        var native = items.FirstOrDefault(t => t.Native);
        var tile = Tile(body, x, y, w, 186);
        Caption(tile, "安静模式", 22, 14, w - 40, 32, 18, Ink, true);
        Caption(tile, native == null ? "仅内置授权应用可用。只读卡不会接管应用或关闭进程。" :
            $"{native.Name}   ·   " + (native.Quiet ? "已有偏好，启动时复核有效范围" : "未设置"), 22, 50, w - 40, 28, 14, Accent, true);
        Caption(tile, "相同条件下从受管入口直接启动。正常退出后等待自然结束，仍在运行的组件保留。", 22, 80, w - 40, 36, 13, Muted);
        if (!demo && LabProfile.Current is { Host: not null, LaunchId: not null } profile && native != null)
            ActionButton(tile, native.Quiet ? "撤回安静模式" : "设置安静模式", 22, 128, 156, 37, async () => await Configure(profile), true).Enabled = !configuring && !loading;
        Caption(body, "启动方式与权限", x, y + 208, w, 33, 18, Ink, true);
        Caption(body, "受管应用：从首页启动，或在管理详情中创建个人桌面和开始菜单快捷方式。\n只读应用：选择「跟随使用」后照常打开软件。仅观察本次使用，不修改原入口。", x, y + 248, w, 74, 14, Muted);
        ActionButton(body, "管理详情", x, y + 340, 122, 36, OpenDetails).Enabled = demo || native != null || HasRule();
        if (!demo && LabProfile.Current == null) ActionButton(body, "打开只读规则…", x + 136, y + 340, 155, 36, () => { var r = RulePicker.Choose(this); if (r != null) OpenDetails(r); });
    }
    private void DrawActivity(int x, int y, int w, int h)
    {
        var sessions = items.FirstOrDefault(t => t.Native)?.Dashboard?.History ?? [];
        Caption(body, "最近受管会话", x, y, w - 195, 36, 18, Ink, true);
        ActionButton(body, "观察进程与资源  ↗", x + w - 175, y, 175, 35, () => OpenCenter(null));
        y += 55;
        if (sessions.Length == 0) Caption(body, "暂无本机受管会话。只读应用的抽样时间线位于应用中心，不会自动写入历史。", x, y, w, 64, 14, Muted);
        int count = Math.Max(1, (h - y - 50) / 66);
        foreach (var s in sessions.Take(count))
        {
            var row = Tile(body, x, y, w, 57);
            Caption(row, s.Last.LocalDateTime.ToString("MM-dd  HH:mm"), 18, 8, 136, 40, 14, Muted);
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
            Caption(row, result, 165, 8, w - 340, 40, 14, Ink, true);
            Caption(row, $"强制请求 {s.ForceRequests} 次", w - 144, 8, 135, 40, 13, s.ForceRequests > 0 ? Amber : Muted);
            y += 66;
        }
        if (sessions.Length > 0) ActionButton(body, "查看完整活动", x, y, 150, 34, () => { OpenDetails(); if (detail is MainForm form) form.ShowHistory(); });
    }
    private async Task Configure(LabProfile profile)
    {
        if (configuring) return;
        configuring = true;
        try { await QuietPlan.Configure(this, profile); }
        catch (Exception e) when (e is not OutOfMemoryException) { if (!IsDisposed) Warn(e is InvalidOperationException ? e.Message : "无法核验本机条件，未开启安静模式。"); }
        finally { configuring = false; if (!IsDisposed) await Reload(); }
    }
    private void Warn(string text) => MessageBox.Show(this, text, "后台透明管家", MessageBoxButtons.OK, MessageBoxIcon.Information);
    private static bool HasRule() => File.Exists(Path.Combine(AppContext.BaseDirectory, "rules", "app.json"));
    private void Launch(HomeItem item)
    {
        if (demo || !item.Native || item.Dashboard?.CanLaunch != true || LabProfile.Current is not { Host: not null, LaunchId: string id } ||
            Environment.ProcessPath is not string path || !Path.GetFileName(path).Equals("BTM.exe", StringComparison.OrdinalIgnoreCase)) return;
        using var process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory, ArgumentList = { "--launch", id } });
        if (process == null) throw new InvalidOperationException();
        freshness = "已提交 · 请查看托盘";
        items = items.Select(entry => entry == item ? entry with { Dashboard = entry.Dashboard! with { CanLaunch = false } } : entry).ToArray();
        Draw();
    }
    private void OpenDetails() => OpenDetails(null);
    private void OpenDetails(Rule? rule)
    {
        if (detail is { IsDisposed: false })
        {
            if (detail.WindowState == FormWindowState.Minimized) detail.WindowState = FormWindowState.Normal;
            detail.Activate();
            if (rule != null) Warn("已打开详情，请从其中的「切换应用」加载新规则。");
            return;
        }
        detail = new MainForm(demo, rule);
        detail.FormClosed += async (_, _) => { if (!IsDisposed) await Reload(); };
        detail.Show(this);
    }
    private void OpenCenter(HomeItem? item, bool observe = false)
    {
        if (demo && item == null) observe = false;
        if (center is { IsDisposed: false })
        {
            if (center.WindowState == FormWindowState.Minimized) center.WindowState = FormWindowState.Normal;
            center.Activate();
            if (item != null) center.FocusCard(item.Key);
            if (observe && !demo) Warn("应用中心已经打开。为避免打断原有观察，请在其中勾选目标并从「观察」开始抽样。");
            return;
        }
        center = new StudyCenter(demo);
        if (item != null) center.ChooseTarget(item.Card?.Key, observe);
        else if (observe) center.StartWatching();
        center.FormClosed += async (_, _) => { if (!IsDisposed) await Reload(); };
        center.Show(this);
    }
}

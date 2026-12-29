using BTM.Core;

namespace BTM.App;

internal sealed partial class HomeForm
{
    private static readonly Color Canvas = Color.FromArgb(250, 249, 243), Ink = Color.FromArgb(37, 47, 42),
        Muted = Color.FromArgb(89, 99, 93), Accent = Color.FromArgb(35, 95, 84), Mint = Color.FromArgb(222, 232, 221),
        Amber = Color.FromArgb(144, 77, 37), Seal = Color.FromArgb(164, 66, 43), Hair = Color.FromArgb(199, 203, 191);
    private const string Ui = "Microsoft YaHei UI", Song = "STSong", Mono = "Consolas";
    private static readonly string[] Sections = ["总览", "应用列表", "后台活动", "行为知识库", "启动与退出"];
    private readonly Panel rail = new() { BackColor = Color.FromArgb(240, 239, 230) }, body = new() { BackColor = Canvas };
    private readonly Dictionary<(string, int, bool), Font> fonts = new();
    private readonly Bitmap seed = HomeArt.Load("Seed"), ginkgo = HomeArt.Load("Ginkgo");
    private readonly ToolTip tips = new();
    private int Px(int n) => (int)Math.Round(n * DeviceDpi / 96d);
    private int Logical(int n) => (int)Math.Floor(n * 96d / DeviceDpi);
    private Font Face(int size, bool bold = false, string family = Ui)
    {
        var key = (family, Px(size), bold);
        if (!fonts.TryGetValue(key, out var font))
        {
            font = new Font(family, key.Item2, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
            if (family == Song && font.Name.Equals("Microsoft Sans Serif", StringComparison.OrdinalIgnoreCase))
            {
                font.Dispose(); font = new Font("SimSun", key.Item2, FontStyle.Regular, GraphicsUnit.Pixel);
            }
            fonts[key] = font;
        }
        return font;
    }
    private void Place(Control p, Control c, int x, int y, int w, int h)
    {
        c.SetBounds(Px(x), Px(y), Px(Math.Max(1, w)), Px(Math.Max(1, h)));
        p.Controls.Add(c);
    }
    private void Caption(Control p, string text, int x, int y, int w, int h, int size, Color color,
        bool bold = false, string family = Ui)
    {
        var label = new Label { AutoEllipsis = true, UseMnemonic = false, ForeColor = color, Font = Face(size, bold, family),
            Text = text, TextAlign = ContentAlignment.MiddleLeft };
        Place(p, label, x, y, w, h);
        if (text.Length > 16) tips.SetToolTip(label, text);
    }
    private void RuleLine(Control p, int x, int y, int w, Color? color = null) =>
        Place(p, new Panel { BackColor = color ?? Hair }, x, y, w, 1);
    private Button ActionButton(Control p, string text, int x, int y, int w, int h, Action run, bool primary = false, bool flat = false)
    {
        var b = new Button { Text = text, Font = Face(14), FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand,
            UseMnemonic = false, BackColor = primary ? Accent : p.BackColor, ForeColor = primary ? Color.White : Accent,
            UseVisualStyleBackColor = false };
        b.FlatAppearance.BorderSize = primary || flat ? 0 : 1;
        b.FlatAppearance.BorderColor = Color.FromArgb(157, 174, 161);
        b.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(22, 62, 55) : Mint;
        b.FlatAppearance.MouseDownBackColor = primary ? Ink : Mint;
        b.Click += (_, _) =>
        {
            try { run(); }
            catch (Exception e) when (e is not OutOfMemoryException) { Warn("无法打开此功能，请核对当前版本和本机配置。"); }
        };
        Place(p, b, x, y, w, h);
        return b;
    }
    private static void Clear(Panel p) { while (p.Controls.Count != 0) p.Controls[0].Dispose(); }
    private void Draw()
    {
        if (IsDisposed || WindowState == FormWindowState.Minimized) return;
        SuspendLayout(); rail.SuspendLayout(); body.SuspendLayout();
        try
        {
            tips.RemoveAll(); Clear(rail); Clear(body);
            int width = Math.Max(802, Logical(ClientSize.Width)), height = Math.Max(536, Logical(ClientSize.Height));
            int side = width >= 1040 ? 202 : 156, pad = width >= 1040 ? 36 : 18, w = width - side - pad * 2;
            var scroll = AutoScrollPosition;
            rail.SetBounds(scroll.X, scroll.Y, Px(side), Px(height));
            body.SetBounds(scroll.X + Px(side), scroll.Y, Px(width) - Px(side), Px(height));
            DrawRail(side, height);
            Caption(body, $"0{page + 1}  /", pad, 12, 62, 46, 16, Seal, false, Mono);
            Caption(body, Sections[page], pad + 62, 12, w - 458, 46, 17, Ink, true);
            ActionButton(body, "◉  Lumen", pad + w - 384, 18, 100, 34, () =>
            {
                using var light = new LumenDialog(reading?.Name, demo);
                light.ShowDialog(this);
            }, flat: true);
            Caption(body, freshness, pad + w - 276, 17, 195, 36, 13, failed ? Amber : Muted);
            ActionButton(body, "刷新", pad + w - 76, 18, 76, 34, async () => await Reload()).Enabled = !loading;
            RuleLine(body, pad, 69, w, Muted);
            int y = 70;
            if (reading is { } open) { DrawPlate(open, pad, y, w, height); return; }
            if (page == 0)
            {
                int heroHeight = Math.Clamp(height - 500, 162, 265);
                DrawOverview(pad, y, w, heroHeight);
                y += heroHeight;
            }
            if (page == 4) DrawSettings(pad, y, w);
            else if (page == 2) DrawActivity(pad, y, w, height);
            else DrawRows(pad, y, w, height);
        }
        finally { body.ResumeLayout(); rail.ResumeLayout(); ResumeLayout(); }
    }
    private void DrawRail(int side, int height)
    {
        int left = side > 180 ? 20 : 10, icon = side > 180 ? 52 : 39;
        Place(rail, new PictureBox { Image = seed, SizeMode = PictureBoxSizeMode.Zoom }, left, 30, icon, 56);
        Caption(rail, "见 微", left + icon + 5, 24, side - left - icon - 8, 40, 29, Ink, false, Song);
        Caption(rail, "后台透明管家", left + icon + 6, 63, side - left - icon - 7, 22, 12, Muted);
        int pitch = height < 620 ? 44 : 52;
        for (int i = 0; i < Sections.Length; i++)
        {
            int n = i, top = (height < 620 ? 108 : 140) + i * pitch;
            var nav = ActionButton(rail, Sections[i], left, top, side - 2 * left, pitch - 6, () => Go(n), flat: true);
            nav.Padding = new Padding(Px(side > 180 ? 54 : 39), 0, 0, 0);
            nav.TextAlign = ContentAlignment.MiddleLeft; nav.AccessibleName = Sections[i];
            nav.Font = Face(15, i == page);
            nav.BackColor = page == i ? Mint : rail.BackColor; nav.ForeColor = page == i ? Accent : Ink;
            nav.Paint += (_, e) =>
            {
                if (n == page)
                {
                    using var accent = new SolidBrush(Accent);
                    e.Graphics.FillRectangle(accent, 0, 0, Px(3), nav.Height);
                }
                TextRenderer.DrawText(e.Graphics, $"0{n + 1}", Face(13, false, Mono), new Rectangle(Px(13), 0, Px(25), nav.Height),
                    n == page ? Accent : Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            };
        }
        if (!demo) ActionButton(rail, "跟随已勾选项", left, height - 155, side - left * 2, 36, () => OpenCenter(null, true));
        ActionButton(rail, "应用中心   ↗", left, height - 108, side - 2 * left, 36, () => OpenCenter(null), flat: true);
        RuleLine(rail, left, height - 60, side - 2 * left);
        Caption(rail, demo ? "BTM   /   离线演示" : "BTM   /   按需运行", left, height - 53, side - left - 4, 36, 12, Muted);
        Place(rail, new Panel { BackColor = Hair }, side - 1, 0, 1, height);
    }
    private void Anatomy(RolePlate data, int right, int y, int w, int h)
    {
        int label = 99, picture = Math.Min(w - label, (h - 10) * 352 / 246);
        int height = picture * 246 / 352, top = y + (h - height) / 2;
        Place(body, new Engraving(ginkgo, data) { BackColor = Canvas, AccessibleName = "三层进程图例", AccessibleRole = AccessibleRole.Graphic },
            right - label - picture, top, picture, height);
        (string role, int? count, int pos)[] rows = [("主程序", data.Main, 54), ("托盘", data.Tray, 128), ("后台", data.Background, 195)];
        foreach (var (role, count, pos) in rows)
        {
            int mid = top + height * pos / 246;
            Color color = count is > 0 ? Accent : Muted;
            Caption(body, role, right - label, mid - 14, 53, 26, 13, color);
            Caption(body, count?.ToString() ?? "—", right - 45, mid - 15, 45, 30, 18, color, false, Mono);
            if (count is > 0)
            {
                var dots = new Label { Text = new string('•', Math.Min(6, count.Value)) + (count > 6 ? "+" : ""),
                    Font = Face(10, false, Mono), ForeColor = Accent, AccessibleName = $"{role} {count} 个进程" };
                Place(body, dots, right - label, mid + 9, 53, 13);
            }
        }
    }
    private void DrawOverview(int x, int y, int w, int h)
    {
        var data = RolePlate.From(loading ? [] : items.Select(t => t.Point));
        int left = w * 54 / 100, middle = y + h / 2;
        Anatomy(data, x + w, y, w - left, h);
        Caption(body, "FIG. 01    /    运行剖面", x, middle - 75, left, 24, 13, Accent);
        string title = loading ? "正在核对应用" : failed ? "暂时无法读取" : data.Registered == 0 ? "从添加应用开始" :
            !data.HasSample ? "尚无完整样本" : data.Active == 0 ? "未见登记进程" : "款应用正在运行";
        int size = w >= 782 ? 34 : 26;
        int indent = data.Active > 0 ? size * data.Active.ToString().Length * 2 / 3 + 9 : 0;
        if (indent != 0) Caption(body, data.Active.ToString(), x, middle - 49, indent, 52, size + 4, Seal, false, "Georgia");
        Caption(body, title, x + indent, middle - 48, left - indent, 52, size, Ink, false, Song);
        string hint = loading || failed ? freshness : data.Missing > 0 ? $"仅计完整样本，{data.Missing} 款待核对。" :
            !data.HasSample ? "在应用中心选择程序或导入知识卡。" : data.Main == null ? "角色声明冲突，不分列进程。" :
            data.Active == 0 ? "此刻未见已登记的程序运行。" : $"其中 {data.BackgroundOnly} 款仅在后台运行。";
        Caption(body, hint, x, middle + 6, left, 27, 15, data.Missing > 0 ? Amber : Muted);
        string totals = data.HasSample ? $"{data.Registered} 款登记   ·   {data.Processes} 个进程   ·   {data.PrivateBytes / 1048576d:F1} MiB" : "按需读取   /   不持续扫描";
        Caption(body, totals, x, middle + 43, left, 29, 14, Muted);
        RuleLine(body, x, y + h - 1, w);
    }
}

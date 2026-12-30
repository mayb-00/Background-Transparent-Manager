using BTM.Core;
using System.Drawing.Drawing2D;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BTM.App;

internal sealed class LumenDialog : Form
{
    private readonly ComboBox names = new() { Dock = DockStyle.Fill, MaxLength = 80, AccessibleName = "软件名称" };
    private readonly TextBox result = new() { Dock = DockStyle.Fill, ReadOnly = true, Multiline = true,
        ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None, AccessibleName = "本地知识与依据" };
    private readonly LumenLibrary library;
    private readonly bool demo;
    private readonly bool failed;
    private LumenTopic current;
    private bool selectingResult;
    private CancellationTokenSource? pending;

    internal LumenDialog(string? initial = null, bool example = false)
    {
        demo = example;
        Disposed += (_, _) => pending?.Cancel();
        Text = "Lumen · 本地知识";
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Font;
        Font = new Font("Microsoft YaHei UI", 10);
        ClientSize = new Size(595, 424);
        MinimumSize = new Size(470, 395);
        Padding = new Padding(18);
        MinimizeBox = false;
        ShowInTaskbar = false;
        try { library = new(demo ? [] : LoadFacts()); }
        catch (Exception e) when (e is not OutOfMemoryException) { failed = true; library = new([]); }
        if (!SystemInformation.HighContrast)
        {
            BackColor = result.BackColor = Color.FromArgb(249, 248, 243);
            ForeColor = result.ForeColor = Color.FromArgb(36, 62, 55);
        }
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 5, ColumnCount = 1 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < 5; i++) layout.RowStyles.Add(i == 3 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
        var mark = new Label { Text = "Lumen    /    仅查本地知识 · 未接入模型 · 不上传", AutoSize = true,
            Padding = new Padding(42, 9, 0, 12), AccessibleName = "本地知识模式" };
        mark.Paint += (_, e) =>
        {
            if (SystemInformation.HighContrast) return;
            float radius = Math.Min(mark.Height / 2f, mark.Padding.Left / 2f);
            var box = new RectangleF(0, 0, radius * 2, radius * 2);
            using var path = new GraphicsPath();
            path.AddEllipse(box);
            using var light = new PathGradientBrush(path) { CenterColor = Color.FromArgb(249, 225, 159),
                SurroundColors = [BackColor], InterpolationColors = new ColorBlend(3) {
                    Colors = [BackColor, Color.FromArgb(117, 180, 161), Color.FromArgb(255, 235, 180)],
                    Positions = [0f, .54f, 1f] } };
            e.Graphics.FillPath(light, path);
        };
        layout.Controls.Add(mark, 0, 0);
        names.Items.AddRange(library.Names);
        names.Text = initial ?? "";
        layout.Controls.Add(names, 0, 1);
        var actions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Padding = new Padding(0, 5, 0, 8) };
        void Add(string text, LumenTopic topic)
        {
            var button = new Button { AutoSize = true, Text = text };
            button.Click += (_, _) => ShowAnswer(topic);
            actions.Controls.Add(button);
        }
        Add("找设置", LumenTopic.Settings);
        Add("开机启动", LumenTopic.Startup);
        Add("退出后的后台", LumenTopic.Background);
        if (!demo)
        {
            var check = new Button { AutoSize = true, Text = "核对同目录后台…" };
            check.Click += (_, _) => { using var window = new FolderCheck(); window.ShowDialog(this); };
            actions.Controls.Add(check);
        }
        names.TextChanged += (_, _) => { if (!selectingResult) ShowAnswer(current); };
        layout.Controls.Add(actions, 0, 2);
        layout.Controls.Add(result, 0, 3);
        var back = new Button { Text = "返回", DialogResult = DialogResult.Cancel, Anchor = AnchorStyles.Right, AutoSize = true };
        CancelButton = back;
        var footer = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var search = new Button { Text = "跨软件找设置… (Ctrl+F)", AutoSize = true, Anchor = AnchorStyles.Left,
            Enabled = !demo && !failed };
        search.Click += (_, _) => Search();
        footer.Controls.Add(search, 0, 0);
        footer.Controls.Add(back, 1, 0);
        layout.Controls.Add(footer, 0, 4);
        Controls.Add(layout);
        ShowAnswer(LumenTopic.Settings);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData != (Keys.Control | Keys.F) || demo || failed) return base.ProcessCmdKey(ref msg, keyData);
        Search();
        return true;
    }

    private async void Search()
    {
        using var finder = new SettingFinder(library);
        await FollowAsync(finder.ShowDialog(this), finder.Selected);
    }

    private async Task FollowAsync(DialogResult decision, LumenFact? fact)
    {
        if (decision != DialogResult.OK || fact is null) return;
        selectingResult = true;
        try { names.Text = fact.Name; }
        finally { selectingResult = false; }
        ShowAnswer(fact.Topic, fact);
        result.Focus();
        if (fact.Pin is not { } pin) return;
        using var check = new CancellationTokenSource();
        pending = check;
        try
        {
            var match = await Task.Run(() => StudyProbe.Check(pin, fact.Version, check.Token));
            if (IsDisposed || Disposing || !IsHandleCreated || check.IsCancellationRequested || pending != check) return;
            pending = null;
            ShowAnswer(fact.Topic, fact, match);
        }
        finally { if (pending == check) pending = null; }
    }

    internal static string Explain(LumenFact f)
    {
        var source = f.Source switch { LumenSource.Layout => "界面资源", LumenSource.Observation => "历史观察",
            LumenSource.Documentation => "公开说明", _ => "语言资源" };
        var reference = f.SourceReference is null ? "" : $"\r\n资料出处：{f.SourceReference}";
        if (f.Pin != null) source = "已复核的静态位置 · 固定文件版本";
        return $"{source}   /   {f.Version}\r\n{f.Finding}\r\n尚未确认：{f.Limit}{reference}";
    }

    private static IEnumerable<LumenFact> LoadFacts()
    {
        using var data = typeof(LumenDialog).Assembly.GetManifestResourceStream("BTM.Lumen.facts");
        if (data == null) return [];
        if (data.Length > 262144) throw new InvalidDataException();
        return JsonSerializer.Deserialize<LumenFact[]>(data, new JsonSerializerOptions
        {
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, AllowDuplicateProperties = false,
            RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true,
            Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
        }) ?? throw new InvalidDataException();
    }

    private void ShowAnswer(LumenTopic topic, LumenFact? selected = null, StudyMatch? match = null)
    {
        pending?.Cancel();
        pending = null;
        current = topic;
        var value = names.Text.Trim();
        var answer = selected is null ? library.Find(new(value, null, topic)) : library.FollowSetting(selected);
        var heading = topic switch { LumenTopic.Settings => "找设置", LumenTopic.Startup => "开机启动", _ => "退出后的后台" };
        var note = failed ? "知识包不可用。" : demo ? "演示模式，不加载真实知识。" :
            value.Length == 0 ? "选择或输入软件全名。陌生软件也可以先选一个问题。" :
            answer.Evidence.Count == 0 ? "此名称与问题没有匹配的本地记录。" :
            selected?.Pin != null ? match switch
            {
                StudyMatch.Same => "本次核对：安装文件与资料版本一致，未验证实际界面或当前值。",
                StudyMatch.Changed => "版本或文件已变化，以下仅为历史资料，需重新研究。",
                StudyMatch.Unknown => "无法确认本机版本，以下仅为历史资料。",
                _ => "正在核对安装文件，以下暂按历史资料显示。"
            } :
            selected is not null ? $"仅显示所选资料版本 {selected.Version}，未核对本机版本。" :
            "按名称查到历史资料，未核对本机版本。";
        var lines = new List<string> { heading + "  ·  " + note };
        lines.AddRange(answer.Evidence.Select(Explain));
        lines.Add("可以这样核对\r\n" + answer.NextStep);
        lines.Add("本页未启动应用、读取设置或执行清理。");
        result.Text = string.Join("\r\n\r\n", lines);
        result.SelectionStart = 0;
        result.ScrollToCaret();
    }
}

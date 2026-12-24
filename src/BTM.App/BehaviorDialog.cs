using BTM.Core;

namespace BTM.App;

// No text capture, registry writes, process actions, external links or saved preferences.
internal sealed class BehaviorDialog : Form
{
    private static ComboBox Choices(params string[] options)
    {
        var box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
        box.Items.AddRange(options);
        box.SelectedIndex = 0;
        return box;
    }
    private static CheckBox Check(string text) => new() { Text = text, AutoSize = true, UseMnemonic = false };
    private static NumericUpDown Count() => new() { Minimum = -1, Maximum = 1000000, Value = -1, Width = 100 };
    private readonly ComboBox kind = Choices("推广弹窗", "内容推荐", "附带下载", "附带安装");
    private readonly ComboBox stage = Choices("尚不确定", "安装或升级时", "正常使用中", "确认退出后");
    private readonly ComboBox answer = Choices("尚不确定", "需要，保留", "明确不需要", "必要功能或无法分开");
    private readonly CheckBox source = Check("我已核实来源是本应用，而不是其他软件或网页");
    private readonly CheckBox separate = Check("厂商提供单独、可恢复的选项，不影响必要功能");
    private readonly NumericUpDown before = Count(), after = Count();
    private readonly CheckBox matched = Check("两次版本、操作、观察时长和环境相同");
    private readonly ComboBox normal = Choices("正常功能尚未核验", "正常功能和安全提醒均保留", "正常功能或安全提醒受影响");
    private readonly TextBox result = new() { Multiline = true, ReadOnly = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Vertical };
    private readonly bool same, shared, showEditorExample, simulation;

    internal BehaviorDialog(StudyRule card, bool same, bool shared, bool demo)
    {
        this.same = same; this.shared = shared; simulation = demo;
        showEditorExample = demo || string.Equals(card.Main, "Code.exe", StringComparison.OrdinalIgnoreCase);
        Text = demo ? "非必要行为治理 · 虚构示例" : "非必要行为治理 · 只读核对";
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(680, 610); MinimumSize = new Size(520, 450);
        var panel = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(14), ColumnCount = 2, AutoScroll = true };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Controls.Add(panel);
        static Label Caption(string text) => new() { Text = text, UseMnemonic = false, AutoSize = true, Anchor = AnchorStyles.Left };
        void Row(Control value, string? label = null, bool expand = false)
        {
            int i = panel.RowCount++;
            panel.RowStyles.Add(expand ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
            if (label != null) panel.Controls.Add(Caption(label), 0, i);
            panel.Controls.Add(value, label == null ? 0 : 1, i);
            if (label == null) panel.SetColumnSpan(value, 2);
        }
        Row(Caption($"{(demo ? "虚构示例" : "打开时核对")} · {card.Name} · {card.Version}"));
        Row(Caption("只根据你的回答整理建议。不读取弹窗内容，不改设置，不保存回答。"));
        Row(kind, "想核对的行为"); Row(stage, "发生阶段"); Row(answer, "你的判断");
        Row(source); Row(separate);
        Row(Caption("选填 · 手动核对前后次数（−1 表示未知，不能把没观察填成 0）"));
        var counts = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        counts.Controls.AddRange([Caption("调整前"), before, Caption("调整后"), after]);
        Row(counts); Row(matched); Row(normal, "正常使用");
        result.MinimumSize = new Size(0, 130);
        Row(result, expand: true);
        var actions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
        var close = new Button { Text = "关闭", DialogResult = DialogResult.Cancel, AutoSize = true };
        var reset = new Button { Text = "清空本页", AutoSize = true };
        actions.Controls.AddRange([close, reset]); Row(actions); CancelButton = close;
        void ClearCounts() { before.Value = after.Value = -1; matched.Checked = false; normal.SelectedIndex = 0; }
        void ClearAnswers() { answer.SelectedIndex = 0; source.Checked = separate.Checked = false; ClearCounts(); UpdateReview(); }
        reset.Click += (_, _) => { kind.SelectedIndex = stage.SelectedIndex = 0; ClearAnswers(); };
        kind.SelectedIndexChanged += (_, _) => ClearAnswers();
        stage.SelectedIndexChanged += (_, _) => ClearAnswers();
        answer.SelectedIndexChanged += (_, _) => { ClearCounts(); UpdateReview(); };
        foreach (var check in new[] { source, separate }) check.CheckedChanged += (_, _) => { ClearCounts(); UpdateReview(); };
        matched.CheckedChanged += (_, _) => UpdateReview();
        normal.SelectedIndexChanged += (_, _) => UpdateReview();
        foreach (var count in new[] { before, after }) count.ValueChanged += (_, _) => UpdateReview();
        if (demo)
        {
            stage.SelectedIndex = 2; answer.SelectedIndex = 2; source.Checked = separate.Checked = true;
            before.Value = 3; after.Value = 0; matched.Checked = true; normal.SelectedIndex = 1;
        }
        UpdateReview();
    }

    private void UpdateReview()
    {
        var review = BehaviorReview.Assess((OptionalBehavior)kind.SelectedIndex, (BehaviorStage)stage.SelectedIndex,
            (UserAssessment)answer.SelectedIndex, new(same, shared, source.Checked, separate.Checked));
        string next = review.Outcome switch
        {
            ReviewOutcome.Preserve => "保留原状。不要关闭安全告警、更新、正常通知或用户主动下载。",
            ReviewOutcome.AskUser => "先区分你需要的功能与额外行为。不能仅凭窗口出现、进程名或资源活动认定推广。",
            ReviewOutcome.CheckStage => "请先确定发生阶段。关窗或收托盘不一定是退出。",
            ReviewOutcome.CheckIdentity => "主程序或卡片版本未核实。请重新核对签名、版本和当前知识卡。",
            ReviewOutcome.CheckSharing => "存在共享声明，请先核对其他应用的依赖，不单独调整。",
            ReviewOutcome.CheckSource => "来源尚未核实。请在应用自身的提示或设置中核对，不按时间先后归因。",
            ReviewOutcome.CheckSetting => "仅考虑厂商提供的独立选项。若只有总开关、无法单独恢复或影响不明，请保留。",
            _ => "如自行调整，请先记下原值，只改这一项，在相同条件下复查。" + (review.Behavior switch
            {
                OptionalBehavior.Promotion => "查找推广消息选项，保留安全告警和正常通知。",
                OptionalBehavior.Recommendation => "区分内容推荐与订阅消息，不关闭整个通知渠道。",
                OptionalBehavior.ExtraDownload => "仅核对可选内容的自动获取，不中断已有下载、更新或同步。",
                _ => "在安装或升级界面核对独立的可选附加项；不卸载已有程序。"
            })
        };
        var comparison = BehaviorComparison.Check(review, (int)before.Value, (int)after.Value,
            matched.Checked && normal.SelectedIndex != 0, normal.SelectedIndex != 2);
        string outcome = comparison switch
        {
            ComparisonOutcome.Regression => "正常功能受影响或行为增加。停止试验；如有调整，按原记录核对恢复。",
            ComparisonOutcome.NoBaseline => "调整前未复现，不能证明有效。",
            ComparisonOutcome.NotSeenAgain => "本次未再观察到，不能证明长期有效。",
            ComparisonOutcome.StillPresent => "调整后仍出现，未消除。",
            _ => "证据不足，不判断治理效果。"
        };
        if (comparison == ComparisonOutcome.Regression) next = "优先保护正常功能和安全提醒。";
        string guide = showEditorExample && review.Behavior == OptionalBehavior.Recommendation &&
            review.Stage == BehaviorStage.InUse && comparison != ComparisonOutcome.Regression &&
            review.Outcome is ReviewOutcome.CheckSetting or ReviewOutcome.Compare
            ? "\r\n\r\n厂商示例（仅 VS Code 扩展推荐通知，不是当前应用识别结果）：在设置中搜索 @id:extensions.ignoreRecommendations。" +
              "先核对普通窗口、当前配置及原值。若有设置同步、工作区覆盖、只读限制或策略控制，先保留。勾选后仍可主动查看推荐。" +
              "恢复时在原范围还原原值；原先未设置才用重置。此项不控制更新或附带下载。"
            : "";
        if (simulation && guide.Length != 0 && review.Outcome == ReviewOutcome.Compare)
            guide += "\r\n\r\n" + SimulateReturn();
        result.Text = next + "\r\n\r\n" + outcome + "\r\n" + (review.Stage == BehaviorStage.AfterExit ?
            "退出后再现可结合用后后台核对；时间关联不证明归属。" : "事后清理不能阻止安装或使用期间已发生的行为。") + guide;
    }

    private static string SimulateReturn()
    {
        var binding = System.Security.Cryptography.SHA256.HashData("BTM/demo/optional"u8);
        var before = "{ /* example */ \"editor.fontSize\": 14, }"u8;
        var plan = RecommendationSetting.Preview(before, binding);
        var (after, receipt) = plan.Prepare(before, binding);
        var state = RecommendationSetting.Recover(after, binding, receipt, out var restored);
        return state == SettingReturn.Changed && before.SequenceEqual(restored)
            ? "内存演练：未设置 → 忽略扩展推荐通知 → 恢复为未设置。虚构配置逐字节还原，未读写你的配置。"
            : "内存演练未通过，未读写你的配置。";
    }
}

using BTM.Core;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BTM.App;

internal static class StudyReport
{
    private static string Basis(EvidenceBasis basis) => basis switch
    {
        EvidenceBasis.Snapshot => "本次快照", EvidenceBasis.Series => "本轮累计", EvidenceBasis.SavedSummary => "本版已存",
        EvidenceBasis.Declaration => "卡片声明", _ => "尚待核对"
    };
    private static string Label(StudyFinding finding) => finding switch
    {
        StudyFinding.Tray => "托盘", StudyFinding.Background => "后台", StudyFinding.Service => "服务依赖",
        StudyFinding.SharedFile => "重叠程序路径", StudyFinding.SharedService => "重叠服务名", StudyFinding.MultipleMain => "主程序进程",
        StudyFinding.HiddenMain => "未见主窗口", StudyFinding.EnabledLogin => "匹配的当前账户登录项",
        StudyFinding.ParentPair => "同一快照父子线索", StudyFinding.NoParent => "无同快照父进程证据",
        StudyFinding.ShellHint => "外壳父进程线索", StudyFinding.ManagerHint => "管家父进程线索",
        StudyFinding.Clear => "稳定归零", StudyFinding.Persists => "稳定仅后台", StudyFinding.Returns => "后台再现",
        StudyFinding.LoginChange => "登录项数量有变化", StudyFinding.Gap => "样本中断", StudyFinding.VersionMismatch => "版本变化",
        StudyFinding.NoSnapshot => "缺少完整快照", StudyFinding.UnverifiedVersion => "版本未知",
        StudyFinding.LoginUnknown => "登录项状态未知", StudyFinding.AmbiguousLabel => "同角色标签重复",
        StudyFinding.NotObserved => "未见登记进程", _ => "未知"
    };
    internal static string GoalName(UsageGoal goal) => goal switch
    {
        UsageGoal.KeepAvailable => "保持可用", UsageGoal.FinishTasks => "等待任务", UsageGoal.PreferQuiet => "核对用后后台", _ => "仅观察（默认）"
    };
    internal static string Live(ObservationRun run)
    {
        string step = run.Phase switch
        {
            RunPhase.InUse => "主程序在场", RunPhase.InTray => "托盘仍在", RunPhase.BackgroundOnly => "稳定仅后台",
            RunPhase.Empty => "稳定归零", RunPhase.Settling => "等待稳定复查", RunPhase.Interrupted => "证据中断", _ => "等待主程序"
        };
        string source = run.Clue switch
        {
            StartClue.AlreadyPresent => "开始时已在运行", StartClue.ShellParent => "外壳父进程，具体来源未知",
            StartClue.ManagerParent => "管家父进程线索", StartClue.Appeared => "新出现，来源未知",
            StartClue.Replacement => "主实例更换", StartClue.Reopened => "主程序再次出现", _ => "来源未核实"
        };
        string gap = run.ArrivalDelay is { } delay ? $" · 采样间隔 {delay.TotalSeconds:F1}s（非启动耗时）" : "";
        return $"本轮 · {step} · {source}{gap}" + (run.StartedWithBackground ? " · 启动前已有后台" : "");
    }
    internal static string Describe(StudyRule card, IEnumerable<StudyRule> cards, StudyPoint? point, BehaviorFacts? saved,
        BehaviorFacts? current, UsageGoal goal, bool demo, LifecycleTrace? trace = null, int[]? common = null, WorkSnapshot? work = null)
    {
        var library = cards.ToArray();
        var report = ApplicationStudy.Describe(card, library, point, saved, current);
        var candidate = Adaptation.Assess(card, library, point, trace, saved);
        var plan = ObservationPlan.For(card, report, goal);
        var lines = new List<string> { $"{card.Name}    /    登记版本 {card.Version}" + (demo ? "    ·    虚构样本" : ""),
            "只读档案 03    /    建议不是启动、配置或清理许可", "",
            $"当前证据 {candidate.Level}　" + (candidate.Level switch
            {
                Coverage.L0 => "身份或样本待核验", Coverage.L1 => "安装与版本匹配，尚未见完整主程序证据",
                Coverage.L2 => "已见主程序与登记角色", _ => "本段见到空闲、使用与稳定归零"
            }),
            "仅评估本次证据，非软件总体评级。首页只用单次快照，连续轨迹请看应用中心。",
            "候选方案　" + string.Join(" → ", candidate.Steps.Select(Step)),
            "下一步　" + plan.Next,
            "参考问题（按声明文件名选取，不证明身份）", plan.Question, "", "跟随目标　" + GoalName(goal), plan.Boundary,
            "最长 30 分钟，随时可停止。不会替你判断消息、播放或传输是否完成。", "", "证据索引" };
        if (plan.Guide == FieldGuide.Browser) lines.Add(BrowserStudyPage.Boundary);
        var protocol = StudyProtocol.Review(card, library, point, trace);
        lines.Add($"本段完整观察周期 {protocol.Cycles} 次 · 空闲 → 主程序 → 稳定归零，不是启动次数");
        lines.Add(NextSamples(protocol));
        if (work != null) lines.AddRange(WorkPage.Lines(work));
        if (candidate.Patterns.Length != 0) lines.Add("本次与历史线索　" + string.Join(" · ", candidate.Patterns.Select(p => p switch
        {
            Pattern.MultipleMain => "多主进程", Pattern.Hidden => "主窗未见", Pattern.Tray => "有托盘",
            Pattern.Persistent => "曾稳定仅后台", Pattern.Cleared => "曾稳定归零", Pattern.Returned => "后台再现",
            Pattern.LoginChanged => "登录项匹配变化", Pattern.Shared => "共享声明", Pattern.Replacement => "更换或重开",
            Pattern.Preexisting => "启动前已有后台", _ => "待核实"
        })));
        foreach (var group in report.Evidence.GroupBy(e => e.Basis))
            lines.Add(Basis(group.Key) + "　" + string.Join(" · ", group.Select(e => Label(e.Finding) + " × " + e.Count)));
        if (saved != null && report.Advice == StudyAdvice.ValidateIdentity) lines.Add("已存次数仅属于登记卡片，不能套用到未核实版本。");
        lines.Add(""); lines.Add("声明结构（不等于已在运行）");
        foreach (var node in candidate.Components)
        {
            var c = card.Components[node.Index - 1];
            lines.Add($"{c.Label}　/　{c.File}　× {node.Instances?.ToString() ?? "—"}" +
                (node.Shared ? "　重叠声明" : "") + (node.Ambiguous ? "　同角色标签重复" : ""));
        }
        lines.AddRange(card.Services.Select(s => "声明服务　/　" + s));
        foreach (var other in library.Where(c => c.Key != card.Key && c.Shares(card))) lines.Add("可能共享　/　" + other.Name);
        if (trace?.Inspect(card, library, point) is { } timeline)
            lines.AddRange(ComponentPage.Lines(card, timeline, common ?? []));
        else if (trace != null) lines.Add("动态关系待核实：需要完整、版本匹配且标签唯一的样本。");
        if (report.Links.Length > 0) lines.Add("\n同快照关系线索（非所有权）");
        lines.AddRange(report.Links.Take(64).Select(l => $"{(l.ParentInSnapshot ? l.Parent : "未见父项")} → {l.Label}　× {l.Instances}"));
        return string.Join(Environment.NewLine, lines).ReplaceLineEndings(Environment.NewLine);
    }
    internal static string NextSamples(StudyProtocol protocol) => "对照待办 · " + string.Join("；", protocol.Needs.Select(n => n switch
    {
        SampleNeed.Identity => "复核身份和版本", SampleNeed.Roles => "厘清角色", SampleNeed.Sharing => "核对跨卡共享",
        SampleNeed.BaselineAndUse => "从空闲开始观察使用", SampleNeed.ExitOrBackground => "补齐空闲、使用和退出后样本",
        SampleNeed.Repeat => "在同段再次对照", SampleNeed.RecheckReturn => "核对重开或登录变化", _ => "回原应用核对任务"
    }));
    private static string Step(ReviewStep step) => step switch
    {
        ReviewStep.CheckPurpose => "核实文件用途和当前任务", ReviewStep.CheckIdentity => "核对版本和身份", ReviewStep.CheckRoles => "核对角色与标签",
        ReviewStep.ReviewSharing => "复核共享范围", ReviewStep.CheckActivation => "核对激活原因",
        ReviewStep.PreserveTasks => "保留任务并核对用途", ReviewStep.CaptureUse => "从空闲跟随一次",
        ReviewStep.RepeatCycle => "重复对照", ReviewStep.ObserveOnly => "继续只读观察", _ => "待核实"
    };
    internal static string BackgroundLibrary()
    {
        using var source = typeof(StudyReport).Assembly.GetManifestResourceStream("BTM.BackgroundLibrary.md")
            ?? throw new InvalidDataException();
        using var reader = new StreamReader(source, new System.Text.UTF8Encoding(false, true));
        return string.Join("\r\n", reader.ReadToEnd().ReplaceLineEndings("\n").Split('\n')
            .Select(line => line.StartsWith("## ", StringComparison.Ordinal) ? line[3..] :
                line.StartsWith("# ", StringComparison.Ordinal) ? line[2..] : line));
    }

    internal static void Display(Form owner, string title, string text)
    {
        using var form = new Form { Text = title, StartPosition = FormStartPosition.CenterParent, AutoScaleMode = AutoScaleMode.Dpi,
            AutoScaleDimensions = new SizeF(96, 96), ClientSize = new Size(660, 500), MinimizeBox = false };
        using var font = new Font("Microsoft YaHei UI", 10);
        var content = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None,
            BackColor = Color.FromArgb(250, 249, 243), ForeColor = Color.FromArgb(37, 47, 42), Font = font,
            Dock = DockStyle.Fill, Text = text, AccessibleName = title };
        form.Padding = new Padding(20); form.BackColor = content.BackColor;
        form.Controls.Add(content);
        form.Shown += (_, _) => { content.Select(0, 0); content.ScrollToCaret(); };
        form.KeyPreview = true;
        form.KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) form.Close(); };
        form.ShowDialog(owner);
    }

    // Ordered anonymous records. Strictly no raw strings from the file or the machine.
    internal static int Review(string[] args)
    {
        using var output = new StreamWriter(Console.OpenStandardOutput(), new System.Text.UTF8Encoding(false));
        if (args.Length is < 2 or > 17) { output.WriteLine("{\"error\":\"usage\"}"); return 2; }
        try
        {
            var cards = args.Skip(1).Select(RulePicker.ReadCard).ToArray();
            if (cards.DistinctBy(c => c.Key).Count() != cards.Length) throw new InvalidDataException();
            bool discover = args[0] == "--discover-cards";
            bool trace = args[0] == "--trace-cards";
            bool local = trace || discover || args[0] == "--study-cards";
            if ((trace || discover) && cards.Length > 4) { output.WriteLine("{\"error\":\"usage\"}"); return 2; }
            var results = new List<object>();
            bool incomplete = false;
            var samples = new StudyPoint?[cards.Length];
            var tracks = cards.Select(c => new LifecycleTrace(c)).ToArray();
            var activity = cards.Select(_ => new WorkReview()).ToArray();
            var transitions = cards.Select(_ => new Turn[3]).ToArray();
            if (local) for (int frame = 0; frame < (trace ? 3 : 1); frame++)
            {
                if (frame > 0) Thread.Sleep(5000);
                for (int i = 0; i < cards.Length; i++)
                {
                    try { samples[i] = StudyInventory.Read(cards[i]); }
                    catch (Exception e) when (e is not OutOfMemoryException) { samples[i] = null; }
                    if (samples[i] is { } value) tracks[i].Add(value); else tracks[i].Break();
                    if (trace && samples[i] is { Complete: true } framePoint && framePoint.Version == cards[i].Version)
                        activity[i].Add(framePoint);
                    else activity[i].Break();
                    transitions[i][frame] = activity[i].Current.Transition;
                    incomplete |= samples[i] is not { Complete: true } read || read.Version != cards[i].Version || read.Version == "未知";
                }
            }
            for (int i = 0; i < cards.Length; i++)
            {
                var card = cards[i];
                var point = samples[i];
                var study = ApplicationStudy.Describe(card, cards, point);
                var assessment = Adaptation.Assess(card, cards, point, tracks[i]);
                var timeline = tracks[i].Inspect(card, cards, point);
                var work = trace && timeline?.Frames == 3 && activity[i].Frames == 3 ? activity[i].Current : null;
                if (trace && work == null) incomplete = true;
                int[] common = point == null ? [] : Enumerable.Range(0, cards.Length).Where(j => i != j && samples[j] != null)
                    .SelectMany(j => ComponentContext.CommonInstances(card, point, cards[j], samples[j]!)).Distinct().Order().ToArray();
                ComponentDraft? draft = null;
                if (discover && assessment.Level != Coverage.L0)
                {
                    try { draft = StudyDiscovery.Nearby(card, cards, CancellationToken.None); }
                    catch (Exception e) when (e is not OutOfMemoryException) { }
                    incomplete |= draft is not { Partial: false };
                }
                results.Add(new { index = results.Count + 1, guide = ObservationPlan.Match(card), programs = card.Components.Length,
                    assessment.Level, assessment.Patterns, assessment.Steps, assessment.Components,
                    protocol = StudyProtocol.Review(card, cards, point, tracks[i]),
                    timeline, common, work, turns = work == null ? null : transitions[i], candidates = draft?.Options.Count, overlapping = draft?.Options.Count(x => x.Shared), partial = draft?.Partial,
                    candidateHints = draft?.Options.Select(x => x.Hints).ToArray(),
                    study.Advice, study.Evidence, relationships = study.Links.Length,
                    state = assessment.Level == Coverage.L0 ? null : point?.State,
                    processes = assessment.Level == Coverage.L0 ? (int?)null : point!.Processes.Length });
            }
            output.WriteLine(JsonSerializer.Serialize(new { schema = 1, local, incomplete, results },
                new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } }));
            return incomplete ? 1 : 0;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { output.WriteLine("{\"error\":\"invalid-card-set\"}"); return 1; }
    }
}

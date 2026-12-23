using BTM.Core;

namespace BTM.App;

internal sealed partial class StudyCenter
{
    private enum NeedEdit { Append, Undo, Clear }
    private static string Answer(UsageGoal? goal) => goal == null ? "不确定" : StudyReport.GoalName(goal.Value);
    private static string History(NeedHistory history) => history.Answers.Length == 0 ? "尚无记录" :
        string.Join(" → ", history.Answers.Select(c => Answer(c switch
        {
            'O' => UsageGoal.Observe, 'A' => UsageGoal.KeepAvailable, 'T' => UsageGoal.FinishTasks,
            'Q' => UsageGoal.PreferQuiet, _ => (UsageGoal?)null
        })));
    private static bool VerifiedSample(Target t) => t.Card is { } card && t.Series.Last is { Complete: true } p &&
        t.Trace?.Inspect(card, [], p) != null && t.Series.Work.Current.Presence != Presence.Unknown;
    private void EditNeeds(NeedEdit edit, UsageGoal? answer = null)
    {
        var card = Card(); var t = Current!;
        if (timer.Enabled || paused != null) throw new InvalidOperationException("请先停止抽样再记录或撤回需求。");
        var prior = StudyLibrary.Needs(card);
        if (edit == NeedEdit.Append && (!VerifiedSample(t) || t.Answered || t.Trace?.SawMain != true))
            throw new InvalidOperationException("本段需有同版主程序样本，且每段只记录一次。请重新观察后再记录。");
        if (edit != NeedEdit.Append && prior.Answers.Length == 0) return;
        var next = edit switch { NeedEdit.Append => prior.Add(answer), NeedEdit.Undo => prior.Undo(), _ => new NeedHistory() };
        string change = edit switch { NeedEdit.Append => "记录本段需求：" + Answer(answer), NeedEdit.Undo => "撤回最近一条需求", _ => "清空本版需求记录" };
        if (!Yes($"{card.Name} · {card.Version}\n{change}？\n\n更改后：{History(next)}\n\n本账户最多保留最近 5 个选择，超出时最早一条会被丢弃。不会改跟随目标、启动或清理权限。")) return;
        if (busy || IsDisposed || timer.Enabled || paused != null || Current != t) return;
        StudyLibrary.StoreNeeds(card, prior, next);
        if (edit == NeedEdit.Append) t.Answered = true;
        message.Text = change + " · 已回读；跟随目标未改变。";
    }
    private void ShowNeeds()
    {
        var card = Card(); var t = Current!;
        var history = StudyLibrary.Needs(card);
        var current = StudyLibrary.Goal(card);
        var saved = StudyLibrary.Facts(card);
        var library = StudyLibrary.Load(true).Select(pair => pair.Rule).ToArray();
        bool shared = library.Any(c => c.Key != card.Key && c.Shares(card));
        var advice = history.Review(current, saved.Plus(t.Series.Behavior.Facts), VerifiedSample(t) && saved == t.Saved && current == t.Goal, shared);
        string reason = advice.Basis switch
        {
            AdviceBasis.Identity => "没有可核对的同版样本或记录已变化。请重新打开应用中心并观察。",
            AdviceBasis.Sharing => "存在共享声明，请先核对其他应用的需要。",
            AdviceBasis.NoChoices => "未记录明确选择。自然退出、资源活动和任务标注不会被当作个人偏好。",
            AdviceBasis.Uncertain => "最近一次选择不确定，暂不推荐。",
            AdviceBasis.Changed => "近期选择不同，可能存在多种用法。请按本次需求选择。",
            AdviceBasis.MoreChoices => "尚不足连续三次一致的明确选择。",
            AdviceBasis.ConfirmGoal => "最近三次明确选择一致，与现有目标相符。",
            AdviceBasis.ReviewGoal => "最近三次明确选择一致，但与现有目标不同。可在「跟随目标」中自行复核。",
            _ => "有缺测、再现、启动项变化或希望安静时仍留后台，请先核对行为摘要。"
        };
        string result = advice.Suggested is { } goal ? "可考虑：" + Answer(goal) : "暂不推荐更换目标";
        StudyReport.Display(this, "本地需求建议 · 不自动应用", string.Join("\r\n", new[]
        {
            card.Name + " · " + card.Version, "当前跟随目标：" + Answer(current), "由早到晚：" + History(history), "",
            result, reason, "已存：" + saved.Summary, "本轮：" + t.Series.Behavior.Facts.Summary, "",
            "只影响你如何选择只读观察时长。用后安静不等于结束后台。撤回或清空记录不会改变目标。"
        }));
    }
}

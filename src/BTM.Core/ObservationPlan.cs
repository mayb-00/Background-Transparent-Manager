namespace BTM.Core;

// Matching a declaration selects questions to ask, never a program to run or a rule to install.
public enum UsageGoal { Observe, KeepAvailable, FinishTasks, PreferQuiet }
public enum FieldGuide { General, Browser, Playback, Messenger, Transfer, Editor, GameLibrary, Office, Creative }
public sealed record ObservationPlan(FieldGuide Guide, UsageGoal Goal, string Question, string Next, string Boundary)
{
    public static FieldGuide Match(StudyRule rule)
    {
        return StudyProtocol.Select(rule.Main) switch
        {
            Comparison.BrowserWindows or Comparison.BrowserBackground or Comparison.BrowserContent => FieldGuide.Browser,
            Comparison.LocalPlayback or Comparison.MusicPlayback or Comparison.VideoHelpers => FieldGuide.Playback,
            Comparison.MessageDelivery => FieldGuide.Messenger,
            Comparison.TransferQueue => FieldGuide.Transfer,
            Comparison.GameCloud => FieldGuide.GameLibrary,
            Comparison.OfficeSuite => FieldGuide.Office,
            Comparison.CreativeSuite => FieldGuide.Creative,
            Comparison.EditorTerminal => FieldGuide.Editor,
            _ => FieldGuide.General
        };
    }
    public static ObservationPlan For(StudyRule rule, ApplicationStudy study, UsageGoal goal)
    {
        if (!Enum.IsDefined(goal)) throw new ArgumentOutOfRangeException(nameof(goal));
        var guide = Match(rule);
        string question = StudyProtocol.Select(rule.Main) switch
        {
            Comparison.BrowserWindows => "比较最后一个窗口关闭前后；同名进程数不是窗口数，更新服务可能不在卡内。",
            Comparison.BrowserBackground => "对比最后一个窗口关闭前后，核对后台扩展和启动增强；不替你更改策略。",
            Comparison.BrowserContent => "比较关闭标签与关闭最后窗口；内容进程更换不等于重新打开浏览器。",
            Comparison.VideoHelpers => "比较收起、退出和再次打开时的辅助组件；已存在的实例不能归入新一轮。",
            Comparison.LocalPlayback => "分别观察暂停、停止播放和关闭播放器；主窗口隐藏不是播放结束。",
            Comparison.MusicPlayback => "比较后台播放与暂停后的托盘状态，核对缓存或下载；不读取播放内容。",
            Comparison.MessageDelivery => "区分收起到托盘和主动退出，先确认是否需要继续接收消息。",
            Comparison.TransferQueue => "比较传输中、完成后和退出后三组状态；不能用低 CPU 判断传输完成。",
            Comparison.GameCloud => "区分游戏退出与平台退出；核对游戏下载、更新以及游戏结束后的云同步。",
            Comparison.EditorTerminal => "终端、语言服务和扩展可能继续执行任务，不依据窗口退出处理子进程。",
            Comparison.OfficeSuite => "核对文档、其他套件和共享服务；启动器退出不代表编辑结束。",
            Comparison.CreativeSuite => "先核对同步和多产品依赖；服务声明不证明独占。",
            _ => "比较打开前、使用中、正常退出后的完整样本，核对托盘和延迟组件。"
        };
        string next = study.Advice switch
        {
            StudyAdvice.ValidateIdentity => "补齐样本并复核版本、组件和签名，旧结论不外推。",
            StudyAdvice.ReviewSharing => "存在重叠声明，先核对共享范围，不单独处理。",
            StudyAdvice.CheckActivation => "检查自启动与后台再现的关联；无法据此确定发起者。",
            StudyAdvice.PreserveWork => "观察到持续活动，保留并核对组件用途。",
            StudyAdvice.PreferObservation => "已多次归零，建议只读观察。",
            _ => "继续观察；缺测与短暂空样本不能证明退出。"
        };
        string boundary = goal switch
        {
            UsageGoal.KeepAvailable => "希望持续可用：保留通知和托盘，观察到归零后仍继续本次限时抽样。",
            UsageGoal.FinishTasks => "希望任务完成：继续限时观察，由你确认下载、同步或工作是否结束。",
            UsageGoal.PreferQuiet => "希望用后安静：核对退出后仍活动的组件；已稳定仅后台时也可结束本次观察。",
            _ => "仅观察：看到主程序后，稳定归零才提前停止单卡跟随。"
        };
        return new(guide, goal, question, next, boundary);
    }
    public static bool EndSingleFollow(UsageGoal goal, RunPhase phase) => goal switch
    {
        UsageGoal.Observe => phase == RunPhase.Empty,
        UsageGoal.PreferQuiet => phase is RunPhase.Empty or RunPhase.BackgroundOnly,
        _ => false
    };
}

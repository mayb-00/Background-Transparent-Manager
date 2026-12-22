namespace BTM.Core;

// Matching a declaration selects questions to ask, never a program to run or a rule to install.
public enum UsageGoal { Observe, KeepAvailable, FinishTasks, PreferQuiet }
public enum FieldGuide { General, Browser, Playback, Messenger, Transfer, Editor, GameLibrary, Office, Creative }
public sealed record ObservationPlan(FieldGuide Guide, UsageGoal Goal, string Question, string Next, string Boundary)
{
    public static FieldGuide Match(StudyRule rule)
    {
        var file = rule.Main.Split('\\')[^1].ToUpperInvariant();
        return file switch
        {
            "CHROME.EXE" or "FIREFOX.EXE" or "MSEDGE.EXE" => FieldGuide.Browser,
            "VLC.EXE" or "CLOUDMUSIC.EXE" or "DOUYIN.EXE" => FieldGuide.Playback,
            "WECHAT.EXE" or "WEIXIN.EXE" or "QQ.EXE" => FieldGuide.Messenger,
            "BAIDUNETDISK.EXE" or "ONEDRIVE.EXE" => FieldGuide.Transfer,
            "STEAM.EXE" => FieldGuide.GameLibrary,
            "WPS.EXE" or "ET.EXE" or "WPP.EXE" => FieldGuide.Office,
            "CREATIVE CLOUD.EXE" => FieldGuide.Creative,
            "CODE.EXE" => FieldGuide.Editor,
            _ => FieldGuide.General
        };
    }
    public static ObservationPlan For(StudyRule rule, ApplicationStudy study, UsageGoal goal)
    {
        if (!Enum.IsDefined(goal)) throw new ArgumentOutOfRangeException(nameof(goal));
        var guide = Match(rule);
        string question = guide switch
        {
            FieldGuide.Browser => "比较最后一个窗口关闭前后；同名进程数不是窗口数，更新服务可能不在卡内。",
            FieldGuide.Playback => "区分收起窗口、继续播放、托盘退出；不读取播放内容。",
            FieldGuide.Messenger => "区分收起到托盘和主动退出，先确认是否需要继续接收消息。",
            FieldGuide.Transfer => "比较传输中、完成后和退出后三组状态；不能用低 CPU 判断传输完成。",
            FieldGuide.GameLibrary => "核对下载、更新和游戏会话；启动器退出不能代表游戏已结束。",
            FieldGuide.Editor => "终端、语言服务和扩展可能继续执行任务，不依据窗口退出处理子进程。",
            FieldGuide.Office => "核对文档、其他套件和共享服务；启动器退出不代表编辑结束。",
            FieldGuide.Creative => "先核对同步和多产品依赖；服务声明不证明独占。",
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

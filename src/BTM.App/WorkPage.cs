using BTM.Core;

namespace BTM.App;

internal static class WorkPage
{
    internal static readonly string[] Labels = ["播放中", "下载中", "上传中", "同步中", "需要接收消息", "更新中", "暂时离开", "任务已结束", "不确定"];
    private static string Text(CounterTrend activity) => activity switch
    {
        CounterTrend.Increase => "增加", CounterTrend.Repeated => "连续增加", CounterTrend.NoIncrease => "未增", _ => "未知"
    };
    internal static string Counters(WorkSnapshot sample) =>
        $"相邻样本 · CPU 时间 {Text(sample.Cpu)} · 读取 {Text(sample.Reads)} · 写入 {Text(sample.Writes)}";
    internal static string State(WorkSnapshot sample) => sample.Presence switch
    {
        Presence.Visible => "主窗在场", Presence.Hidden => "未见主窗，主程序仍在", Presence.TrayRole => "托盘角色仍在，未核实图标",
        Presence.Background => "仅后台角色", Presence.StableBackground => "仅后台，实例集合稳定至少 5 秒",
        Presence.StableEmpty => "登记进程稳定未见至少 5 秒", Presence.NotSeen => "未见登记进程，不能判断退出", _ => "证据中断或待核验"
    };
    internal static string Transition(Turn turn) => turn switch
    {
        Turn.MainLost => "主程序暂未见，退出原因未知", Turn.MainReturned => "主程序再次出现，可能重开或自动重启",
        Turn.MainReplaced => "主实例更换，请核对更新、崩溃恢复或重新打开", Turn.WindowHidden => "主窗不再可见，不等于退出",
        Turn.WindowReturned => "主窗恢复可见", Turn.ComponentReturned => "组件再次出现，请核对更新或后台需求", _ => ""
    };
    internal static string[] Lines(WorkSnapshot sample) =>
    [
        "退出与任务 · " + State(sample), Counters(sample),
        sample.Question switch
        {
            WorkQuestion.CheckReturn => "请重新核对本轮用途，不沿用此前的退出判断。",
            WorkQuestion.KeepAvailable => "保留现状。是否仍要播放、接收消息或稍后继续使用？",
            WorkQuestion.CheckActivity => "后台有活动。请在原应用核对下载、上传、同步或更新。",
            WorkQuestion.Wait => "继续观察；低活动、暂时离开或未见进程都不表示任务完成。",
            WorkQuestion.NoRegisteredProcess => "仅指本卡登记范围，不代表任务已完成或主动退出。",
            _ => "样本或计数不足，请保留现状并重新核对。"
        },
        "总量变化不区分磁盘、管道和网络，不识别内容、任务种类或退出意图。"
    ];
}

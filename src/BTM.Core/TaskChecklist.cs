namespace BTM.Core;

// Reviewed questions, never evidence of work or permission to dispatch.
public static class TaskChecklist
{
    public static bool Valid(string[] checks) => checks.Length is > 0 and <= 9 &&
        checks.Distinct(StringComparer.Ordinal).Count() == checks.Length &&
        checks.All(value => value != null && Enum.GetNames<TaskDomain>().Contains(value, StringComparer.Ordinal));

    public static string Describe(string[]? checks)
    {
        if (checks == null) return "未配置专项清单，请逐项核对当前任务。";
        if (!Valid(checks)) throw new InvalidDataException();
        return "请先核对：" + string.Join("、", checks.Select(value => value switch
        {
            nameof(TaskDomain.Audio) => "音频输入与输出",
            nameof(TaskDomain.Playback) => "播放与暂停队列",
            nameof(TaskDomain.Download) => "下载、暂停与校验",
            nameof(TaskDomain.Upload) => "上传与服务端确认",
            nameof(TaskDomain.Sync) => "同步与冲突处理",
            nameof(TaskDomain.Meeting) => "通话、会议与录制",
            nameof(TaskDomain.Edit) => "未保存的内容",
            nameof(TaskDomain.Export) => "导出与转码",
            nameof(TaskDomain.Transfer) => "文件传输与接收",
            _ => throw new InvalidDataException()
        })) + "。有任务或不确定时请保留。";
    }
}

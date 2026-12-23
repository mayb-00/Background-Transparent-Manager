using BTM.Core;

namespace BTM.App;

internal static class BrowserStudyPage
{
    internal const string Boundary = "下载、退出提示和窗口关闭由浏览器处理。见微不接管下载或代答提示；仅核对登记后台。";
    internal static readonly string Modules = string.Join("\r\n", new[]
    {
        "浏览器下载 · 历史实验，未随包安装", "",
        "当前管家不接收真实下载状态。选择「本次等待任务」只会延长观察，不会让浏览器继续下载。",
        "隔离实验已验证浏览器按需连接、断开和重新采样。尚未验证关掉最后一个窗口后仍能下载。", "",
        "单独实验模块的范围", "• 本轮任务状态、是否仍有窗口。未覆盖其他账户、隐私窗口、上传、会议或后台扩展。",
        "• 不向管家传递网址、文件名、下载目录、浏览器任务编号或网页内容。",
        "• Chrome 的下载权限本身比这些数据更宽，能接触下载记录并控制下载。此版本不请求该权限。",
        "• 失联或任务消失均不是完成。即便下载完成，也不授予关闭程序的权限。", "",
        "本页只说明本版本能力，不扫描浏览器扩展或系统注册。可通过「查看离线演示 → 模拟下载对照」体验。"
    });
    internal static string Describe()
    {
        var lines = new List<string>
        {
            "模拟下载对照 · 不是本机任务", Boundary,
            "以下假设同一范围的窗口与任务证据完整，每秒核对一次。只读演示，不会结束任何进程。", ""
        };
        void Case(string title, int hold, params (int Windows, TransferState[] Slots)[] script)
        {
            lines.Add(title);
            var study = new DownloadStudy();
            DownloadFinding? prior = null;
            for (int i = 0; i < script.Length + hold; i++)
            {
                var (windows, slots) = script[Math.Min(i, script.Length - 1)];
                var state = study.Observe(new(TimeSpan.FromSeconds(i), windows, true, slots));
                if (prior == state) continue;
                string message = state switch
                {
                    DownloadFinding.WindowPresent => "仍有浏览器窗口",
                    DownloadFinding.Returned => "窗口再次出现，撤回上一轮等待判断",
                    DownloadFinding.Receiving => "仍有下载，继续等待",
                    DownloadFinding.Paused => "仍有暂停任务，其他下载完成不能代替它",
                    DownloadFinding.NeedsAttention => "取消、中断或可恢复，不算成功完成",
                    DownloadFinding.Settling => "未见待传输任务，复查是否有新任务或重开",
                    DownloadFinding.NoTrackedDownloads => "本段未见下载，不代表没有其他后台需求",
                    DownloadFinding.TrackedDownloadsComplete => "已跟踪下载均完成，其他任务和退出意图仍未知",
                    _ => "证据不足，不能确认"
                };
                lines.Add($"  {i,2} 秒   {message}");
                prior = state;
            }
            lines.Add("");
        }
        const TransferState active = TransferState.Active, paused = TransferState.Paused, done = TransferState.Complete;
        Case("01  没有下载", 5, (1, []), (0, []));
        Case("02  两项并行，其中一项暂停后恢复", 5, (1, [active, active]), (0, [paused, active]), (0, [paused, done]),
            (0, [active, done]), (0, [done, done]));
        Case("03  迟到任务与重开", 0, (1, [active]), (0, [done]), (0, [done, active]), (1, [done, active]));
        Case("04  任务中断，随后证据缺失", 0, (1, [active]), (0, [TransferState.Resumable]), (0, []));
        return string.Join("\r\n", lines);
    }
}

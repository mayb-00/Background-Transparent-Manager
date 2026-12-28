using System.Security.Cryptography;
using System.Text.Json;

namespace BTM.Core;

public sealed record InquiryGap(string Domain, string Method, string Reason);
public sealed record InquiryHistory(string Binding, InquiryGap[] Gaps);
public sealed record InquiryQuestion(string Domain, string Question, string[] Methods)
{
    public string Next => Methods.Length == 0 ? "unresolved" : Methods[0];
}

// Propose evidence sources to a reviewer. A method name is neither a capability nor a host operation.
public sealed record TaskInquiry(string Binding, InquiryQuestion[] Questions)
{
    public bool ActionAuthorized => false;
    public bool IdleConfirmed => false;
    public bool ReviewRequired => true;
    public string Mode => "offline-only";
    public const int Revision = 1;
    public int RuleVersion => Revision;

    public static TaskInquiry Plan(OfflineProfile profile, InquiryHistory? history = null)
    {
        if (!profile.Current || profile.TaskChecks is not { } domains || !TaskChecklist.Valid(domains))
            throw new InvalidDataException();
        var questions = domains.Select(Question).ToArray();
        var binding = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new { Scope = "task-inquiry", Revision, Profile = profile, Templates = questions })));
        if (history == null) return new(binding, questions);
        if (history.Binding != binding || history.Gaps is not { Length: <= 64 }) throw new InvalidDataException();
        var excluded = new HashSet<(string Domain, string Method)>();
        foreach (var gap in history.Gaps)
        {
            if (gap == null || gap.Reason is not ("timeout" or "unavailable" or "insufficient" or "occluded" or "unbound") ||
                !questions.Any(q => q.Domain == gap.Domain && q.Methods.Contains(gap.Method)) ||
                !excluded.Add((gap.Domain, gap.Method))) throw new InvalidDataException();
        }
        return new(binding, questions.Select(q => q with
        {
            Methods = q.Methods.Where(m => !excluded.Contains((q.Domain, m))).ToArray()
        }).ToArray());
    }

    private static InquiryQuestion Question(string domain) => domain switch
    {
        "Playback" => new(domain, "同一媒体的播放位置是否推进？其他媒体是否仍暂停待恢复？",
            ["media-clock", "main-controls", "tray-controls", "bound-media-session"]),
        "Download" => new(domain, "当前队列中还有下载、暂停、可恢复或校验项吗？", ["download-roster", "queue-controls"]),
        "Upload" => new(domain, "每个上传项都已有匹配本次请求的最终确认吗？", ["commit-receipts", "upload-roster"]),
        "Sync" => new(domain, "仍有同步、重试、冲突或远端待确认项吗？", ["sync-roster", "sync-indicator"]),
        "Audio" => new(domain, "已核实实例组是否有活动输入或输出会话？", ["audio-session"]),
        "Meeting" => new(domain, "是否还在通话、参会、共享、录制或转换录像？", ["meeting-state", "recording-state"]),
        "Edit" => new(domain, "是否有未保存或待恢复的编辑任务？", ["dirty-state", "recovery-state"]),
        "Export" => new(domain, "导出队列是否仍在编码、封装或完成写入？", ["export-roster", "finalization-state"]),
        "Transfer" => new(domain, "是否有未收尾的传输或未确认的跨组件交接？", ["transfer-roster", "handoff-receipts"]),
        _ => throw new InvalidDataException()
    };
}

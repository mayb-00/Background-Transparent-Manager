namespace BTM.Core;

// Evidence at first contact is separate from any later managed session or authorization.
public sealed record IntakeReview(string State, string Next, string Reason)
{
    public bool ActionAuthorized => false;
    public bool CanStartPolicy => State == "empty-baseline";
    public string Description => State switch
    {
        "empty-baseline" => "空基线，可启用连续复查。",
        "changed" => "两次核验之间有变化，保留。",
        "active" => "已有活动音频，保留。",
        "missing-witness" => "先存后台缺少原窗口见证，保留。",
        "preexisting" => "已有实例，只可另行核对任务，不纳入连续复查。",
        _ => "状态不完整，保留。"
    };

    public static IntakeReview Inspect(DeskPin[]? first, DeskPin[]? second, bool missingWitness, TaskEvidence audio)
    {
        if (first == null || second == null) return new("unknown", "retain", "incomplete");
        if (first.Length == 0 && second.Length == 0)
            return audio.Audio == AudioFact.Unknown ? new("empty-baseline", "observe", "absent") : new("unknown", "retain", "conflict");
        if (first.Length == 0 || second.Length == 0) return new("changed", "retain", "presence");
        string result = QuietReview.Compare(first, second);
        if (result == "incomplete") return new("unknown", "retain", result);
        if (result != "same-sample") return new("changed", "retain", result);
        if (audio.Audio is AudioFact.Render or AudioFact.Capture or AudioFact.Both)
            return new("active", "retain", "audio");
        if (missingWitness) return new("missing-witness", "retain", "unobserved-origin");
        if (audio.Protect) return new("unknown", "retain", "audio");
        return new("preexisting", "review-only", "tasks-unknown");
    }
}

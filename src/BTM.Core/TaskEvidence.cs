namespace BTM.Core;

public enum AudioFact { Unknown, NoActiveSessionSeen, Render, Capture, Both }

// Positive evidence can add a veto. Silence is never permission to close a program.
public sealed record TaskEvidence(AudioFact Audio)
{
    public bool ActionAuthorized => false;
    public bool Protect => Audio != AudioFact.NoActiveSessionSeen;
    public string Summary => Audio switch
    {
        AudioFact.Render => "检测到音频输出会话，保留应用。",
        AudioFact.Capture => "检测到音频输入会话，保留应用。",
        AudioFact.Both => "检测到音频输入和输出会话，保留应用。",
        AudioFact.NoActiveSessionSeen => "未见活动音频会话，不代表没有任务。",
        _ => "音频状态不确定，请保留并另行核对。"
    };

    public static TaskEvidence Assess(bool render, bool capture, bool complete, bool sameGroup) => new(
        !sameGroup ? AudioFact.Unknown : render && capture ? AudioFact.Both : render ? AudioFact.Render :
        capture ? AudioFact.Capture : complete ? AudioFact.NoActiveSessionSeen : AudioFact.Unknown);
}

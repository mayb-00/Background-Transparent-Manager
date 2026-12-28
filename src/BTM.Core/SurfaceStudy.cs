namespace BTM.Core;

public enum SurfaceIntent { Settings, General, LoginPreference, Exit }
public enum SurfaceRole { Command, MenuItem, Label, Tab, Toggle, Other }
public sealed record PublicControl(string Label, SurfaceRole Role, int Container, bool Enabled, bool? Checked, bool? Selected = null);
public sealed record SurfaceAdvice(string Status, string Tool, string? Label = null, bool? Checked = null)
{
    public bool ActionAuthorized => false;
}

public static class SurfaceStudy
{
    public static SurfaceIntent? Recognize(string text, string product) => text switch
    {
        "设置" or "软件设置" or "系统设置" or "偏好设置" => SurfaceIntent.Settings,
        "常规" or "通用" or "基本设置" => SurfaceIntent.General,
        "开机启动" or "开机自动启动" or "开机时自动启动" => SurfaceIntent.LoginPreference,
        "退出" or "退出程序" or "退出应用" or "退出客户端" => SurfaceIntent.Exit,
        _ when !string.IsNullOrWhiteSpace(product) && text == "退出" + product &&
            text is not ("退出登录" or "退出账号" or "退出会议" or "退出账户") => SurfaceIntent.Exit,
        _ => null
    };

    public static SurfaceAdvice Suggest(SurfaceIntent intent, string product, IReadOnlyList<PublicControl> nodes,
        bool complete, bool compactPopup)
    {
        var stop = new SurfaceAdvice("incomplete", "research.stop");
        if (!complete || !Enum.IsDefined(intent) || nodes.Count > 128 ||
            nodes.Any(n => n.Container <= 0 || !Enum.IsDefined(n.Role))) return stop;
        var matches = nodes.Where(n => Recognize(n.Label, product) == intent).ToArray();
        if (matches.Length == 0) return new("gap", "ui.capture");
        if (matches.Length != 1) return new("ambiguous", "research.stop");
        var node = matches[0];
        bool adjacent = nodes.Any(n => n.Container == node.Container && n.Enabled &&
            Recognize(n.Label, product) == SurfaceIntent.Settings);
        bool supported = intent switch
        {
            SurfaceIntent.Exit => compactPopup && (node.Role == SurfaceRole.MenuItem || node.Role == SurfaceRole.Label && adjacent),
            SurfaceIntent.LoginPreference => node.Role == SurfaceRole.Toggle && node.Checked.HasValue,
            SurfaceIntent.General => node.Role is SurfaceRole.Command or SurfaceRole.Tab or SurfaceRole.MenuItem,
            _ => node.Role is SurfaceRole.MenuItem or SurfaceRole.Command || node.Role == SurfaceRole.Label && compactPopup &&
                nodes.Any(n => n.Container == node.Container && n.Enabled && Recognize(n.Label, product) == SurfaceIntent.Exit)
        };
        return !node.Enabled || !supported ? new("review", "research.stop") :
            new("candidate", intent == SurfaceIntent.LoginPreference ? "setting.read" : "ui.find", node.Label,
                intent == SurfaceIntent.LoginPreference ? node.Checked : null);
    }
}

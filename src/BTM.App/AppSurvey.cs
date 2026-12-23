using BTM.Core;

namespace BTM.App;

// Bounded discovery only. No recursive enumeration, configuration writes or imported rules.
internal static partial class AppSurvey
{
    internal sealed record Slot(string Name, params string[] Files);
    internal enum Result { NoMatch, Ambiguous, Unverified, MainNotSeen, MainPresent }
    internal sealed record Row(string Name, Result Result, string? Question);
    internal static readonly Slot[] Slots =
    [
        new("抖音", @"Douyin\Douyin.exe"),
        new("Google Chrome", @"Google\Chrome\Application\chrome.exe"),
        new("Microsoft Edge", @"Microsoft\Edge\Application\msedge.exe"),
        new("Firefox", @"Mozilla Firefox\firefox.exe"),
        new("VLC", @"VideoLAN\VLC\vlc.exe"),
        new("微信", @"Tencent\WeChat\WeChat.exe", @"Tencent\Weixin\Weixin.exe"),
        new("QQ", @"Tencent\QQ\QQ.exe", @"Tencent\QQ\Bin\QQ.exe"),
        new("网易云音乐", @"NetEase\CloudMusic\cloudmusic.exe"),
        new("Steam", @"Steam\steam.exe"),
        new("百度网盘", @"BaiduNetdisk\BaiduNetdisk.exe"),
        new("WPS", @"Kingsoft\WPS Office\office6\wps.exe"),
        new("Adobe Creative Cloud", @"Adobe\Adobe Creative Cloud\ACC\Creative Cloud.exe"),
        new("VS Code", @"Microsoft VS Code\Code.exe")
    ];

    internal static Row Inspect(Slot slot, string[] roots, Action<string> check,
        Func<string, string, StudyRule> generate, Func<StudyRule, StudyPoint> read)
    {
        try
        {
            if (roots.Length == 0) throw new InvalidDataException();
            string? match = null;
            foreach (var root in roots)
            foreach (var file in slot.Files)
            {
                string path = Path.Combine(root, file);
                try { check(path); }
                catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { continue; }
                if (match != null) return new(slot.Name, Result.Ambiguous, null);
                match = path;
            }
            if (match == null) return new(slot.Name, Result.NoMatch, null);
            var card = generate(match, slot.Name);
            if (card.Version == "未知") throw new InvalidDataException();
            var sample = read(card);
            var assessment = Adaptation.Assess(card, [], sample);
            if (assessment.Level == Coverage.L0 || assessment.Steps.Contains(ReviewStep.CheckRoles)) throw new InvalidDataException();
            var plan = ObservationPlan.For(card, ApplicationStudy.Describe(card, [], sample), UsageGoal.Observe);
            return new(slot.Name, sample.State == RuntimeState.Absent ? Result.MainNotSeen : Result.MainPresent, plan.Question);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return new(slot.Name, Result.Unverified, null); }
    }

    internal static string Describe(Row[] rows)
    {
        var lines = new List<string> { "只查 Program Files 下的常见路径，不查自定义或按用户安装位置。未命中不表示未安装。",
            "名称是预设问题，不认证品牌；匹配仅指单个签名主文件、版本与本次快照。未导入知识卡，不代表后台已清空。", "" };
        foreach (var row in rows)
        {
            lines.Add(row.Name + " · " + (row.Result switch
            {
                Result.NoMatch => "常见位置未命中", Result.Ambiguous => "候选不唯一", Result.MainNotSeen => "已核对，未见主程序",
                Result.MainPresent => "已核对，主程序在场", _ => "未能完整核验"
            }));
            if (row.Question != null) lines.Add("    " + row.Question);
        }
        lines.Add("需要进一步观察时，请自行选择已签名主程序生成只读候选并复核。");
        return string.Join("\r\n", lines);
    }
}

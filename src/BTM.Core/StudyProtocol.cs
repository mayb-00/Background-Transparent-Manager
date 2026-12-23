namespace BTM.Core;

// A filename selects a comparison to perform. Nothing in this table identifies a vendor or grants control.
public enum Comparison
{
    General, VideoHelpers, BrowserWindows, BrowserBackground, BrowserContent, LocalPlayback, MessageDelivery,
    MusicPlayback, GameCloud, TransferQueue, OfficeSuite, CreativeSuite, EditorTerminal
}
public enum SampleNeed { Identity, Roles, Sharing, BaselineAndUse, ExitOrBackground, Repeat, RecheckReturn, VerifyTask }
public sealed record StudyProtocol(Comparison Comparison, int Cycles, SampleNeed[] Needs)
{
    public static Comparison Select(string main) => main.Split('\\')[^1].ToUpperInvariant() switch
    {
        "DOUYIN.EXE" => Comparison.VideoHelpers,
        "CHROME.EXE" => Comparison.BrowserWindows,
        "MSEDGE.EXE" => Comparison.BrowserBackground,
        "FIREFOX.EXE" => Comparison.BrowserContent,
        "VLC.EXE" => Comparison.LocalPlayback,
        "WECHAT.EXE" or "WEIXIN.EXE" or "QQ.EXE" => Comparison.MessageDelivery,
        "CLOUDMUSIC.EXE" => Comparison.MusicPlayback,
        "STEAM.EXE" => Comparison.GameCloud,
        "BAIDUNETDISK.EXE" or "ONEDRIVE.EXE" => Comparison.TransferQueue,
        "WPS.EXE" or "ET.EXE" or "WPP.EXE" => Comparison.OfficeSuite,
        "CREATIVE CLOUD.EXE" => Comparison.CreativeSuite,
        "CODE.EXE" => Comparison.EditorTerminal,
        _ => Comparison.General
    };
    public static StudyProtocol Review(StudyRule card, IEnumerable<StudyRule> library, StudyPoint? point, LifecycleTrace? trace)
    {
        var evidence = Adaptation.Assess(card, library, point, trace);
        var needs = new List<SampleNeed>();
        bool roles = evidence.Steps.Contains(ReviewStep.CheckRoles);
        bool valid = point != null && evidence.Level != Coverage.L0 && !roles;
        int cycles = valid && trace != null && trace.Matches(card, point!) ? trace.CompletedCycles : 0;
        if (evidence.Level == Coverage.L0) needs.Add(SampleNeed.Identity);
        if (roles) needs.Add(SampleNeed.Roles);
        if (evidence.Patterns.Contains(Pattern.Shared)) needs.Add(SampleNeed.Sharing);
        if (valid)
        {
            if (evidence.Patterns.Any(p => p is Pattern.Returned or Pattern.Replacement or Pattern.LoginChanged))
                needs.Add(SampleNeed.RecheckReturn);
            if (evidence.Level == Coverage.L1) needs.Add(SampleNeed.BaselineAndUse);
            else if (cycles == 0) needs.Add(SampleNeed.ExitOrBackground);
            if (cycles == 1) needs.Add(SampleNeed.Repeat);
        }
        // No amount of process sampling can answer a task-specific question.
        needs.Add(SampleNeed.VerifyTask);
        return new(Select(card.Main), cycles, [.. needs]);
    }
}

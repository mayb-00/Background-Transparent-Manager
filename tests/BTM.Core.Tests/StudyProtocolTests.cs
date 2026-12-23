using BTM.App;
using BTM.Core;
using Xunit;

public sealed class StudyProtocolTests
{
    private static StudyRule Card(string file = "steam.exe") => new(1, "Fixture", "Studio", "Synthetic", "1",
        [new(file, Role.Main, "main")], []);
    private static StudyPoint Snapshot(int second, int id = 0) => new(DateTimeOffset.UnixEpoch.AddSeconds(second),
        id == 0 ? [] : [new(id, id, 0, Role.Main, "main", 0, 0, true)], true, 0, "1");

    [Fact]
    public void FixedSlotsUseOnlyRelativeProgramPathsAndSelectQuestions()
    {
        Assert.Equal(13, AppSurvey.Slots.Length);
        Assert.Equal(15, AppSurvey.Slots.Sum(s => s.Files.Length));
        foreach (var slot in AppSurvey.Slots)
        foreach (var file in slot.Files)
        {
            Assert.False(Path.IsPathRooted(file));
            Assert.DoesNotContain("..", file);
            Assert.DoesNotContain(':', file);
            Assert.EndsWith(".exe", file);
            Assert.NotEqual(Comparison.General, StudyProtocol.Select(file));
        }
        Assert.Equal(Comparison.General, StudyProtocol.Select("NotChrome.exe"));
    }
    [Theory]
    [InlineData("chrome.exe", Comparison.BrowserWindows)]
    [InlineData("MsEdge.exe", Comparison.BrowserBackground)]
    [InlineData("firefox.exe", Comparison.BrowserContent)]
    [InlineData("DOUYIN.EXE", Comparison.VideoHelpers)]
    [InlineData("vlc.exe", Comparison.LocalPlayback)]
    [InlineData("CloudMusic.exe", Comparison.MusicPlayback)]
    [InlineData("Weixin.exe", Comparison.MessageDelivery)]
    [InlineData("QQ.exe", Comparison.MessageDelivery)]
    [InlineData("Steam.exe", Comparison.GameCloud)]
    [InlineData("BaiduNetdisk.exe", Comparison.TransferQueue)]
    [InlineData("wps.exe", Comparison.OfficeSuite)]
    [InlineData("Creative Cloud.exe", Comparison.CreativeSuite)]
    [InlineData("Code.exe", Comparison.EditorTerminal)]
    public void ProductNamesOnlySelectQuestions(string file, Comparison expected)
    {
        var card = Card(file);
        var report = StudyProtocol.Review(card, [], null, null);
        Assert.Equal(expected, report.Comparison);
        Assert.Equal([SampleNeed.Identity, SampleNeed.VerifyTask], report.Needs);
        Assert.Equal(0, report.Cycles);
        Assert.Equal(Coverage.L0, Adaptation.Assess(card, [], null).Level);
    }
    [Fact]
    public void SurveyRejectsAmbiguityAndErrorsWithoutReadingProcesses()
    {
        var slot = new AppSurvey.Slot("demo", @"studio\steam.exe");
        int reads = 0;
        AppSurvey.Result Inspect(Action<string> check, string[] roots) => AppSurvey.Inspect(slot, roots, check,
            (_, _) => Card(), _ => { reads++; return Snapshot(0); }).Result;
        Assert.Equal(AppSurvey.Result.NoMatch, Inspect(_ => throw new FileNotFoundException(), ["one"]));
        Assert.Equal(AppSurvey.Result.Unverified, Inspect(_ => throw new UnauthorizedAccessException(), ["one"]));
        Assert.Equal(AppSurvey.Result.Unverified, Inspect(_ => throw new InvalidDataException(), ["one"]));
        Assert.Equal(AppSurvey.Result.Unverified, Inspect(_ => { }, []));
        Assert.Equal(AppSurvey.Result.Ambiguous, Inspect(_ => { }, ["one", "two"]));
        Assert.Equal(0, reads);
    }
    [Fact]
    public void SurveyDoesNotTreatFailedSignatureOrVersionChangeAsAbsence()
    {
        var slot = new AppSurvey.Slot("demo", @"studio\steam.exe");
        AppSurvey.Row Inspect(Func<string, string, StudyRule> generate, StudyPoint point) =>
            AppSurvey.Inspect(slot, ["one"], _ => { }, generate, _ => point);
        Assert.Equal(AppSurvey.Result.Unverified, Inspect((_, _) => throw new InvalidDataException(), Snapshot(0)).Result);
        Assert.Equal(AppSurvey.Result.Unverified, Inspect((_, _) => Card(), Snapshot(0) with { Version = "2" }).Result);
        Assert.Equal(AppSurvey.Result.Unverified, Inspect((_, _) => Card(), Snapshot(0) with { Complete = false }).Result);
        Assert.Equal(AppSurvey.Result.MainNotSeen, Inspect((_, _) => Card(), Snapshot(0)).Result);
        Assert.Equal(AppSurvey.Result.MainPresent, Inspect((_, _) => Card(), Snapshot(0, 1)).Result);
    }
    [Fact]
    public void RepeatedEmptySamplesDoNotMultiplyCyclesOrAuthorizeWork()
    {
        var card = Card(); var trace = new LifecycleTrace(card);
        foreach (var frame in new[] { Snapshot(0), Snapshot(1, 1), Snapshot(2), Snapshot(7), Snapshot(8), Snapshot(15) }) trace.Add(frame);
        Assert.Equal(1, trace.CompletedCycles);
        trace.Add(Snapshot(16, 2)); trace.Add(Snapshot(17)); var last = Snapshot(22); trace.Add(last);
        var protocol = StudyProtocol.Review(card, [], last, trace);
        Assert.Equal(2, protocol.Cycles);
        Assert.DoesNotContain(SampleNeed.Repeat, protocol.Needs);
        Assert.Contains(SampleNeed.VerifyTask, protocol.Needs);
        Assert.Equal(Coverage.L3, Adaptation.Assess(card, [], last, trace).Level);
        Assert.Equal(0, StudyProtocol.Review(card, [], last with { }, trace).Cycles);
        Assert.Equal(0, StudyProtocol.Review(Card("other.exe"), [], last, trace).Cycles);
        trace.Add(Snapshot(23) with { Complete = false });
        Assert.Equal(0, trace.CompletedCycles);
    }
    [Fact]
    public void PreexistingAndReplacementDoNotCountAsFullCycles()
    {
        var card = Card(); var trace = new LifecycleTrace(card);
        foreach (var p in new[] { Snapshot(0, 1), Snapshot(1), Snapshot(6), Snapshot(7, 2), Snapshot(8, 3), Snapshot(9), Snapshot(14) }) trace.Add(p);
        Assert.Equal(0, trace.CompletedCycles);
    }
}

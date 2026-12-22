using System.Text;
using BTM.Core;
using Xunit;

public sealed class UnderstandingTests
{
    private static readonly StudyRule A = StudyExample.Cards()[0];
    private static readonly ObservedProcess Main = new(1, 10, 0, Role.Main, "A", 10, 0, true, ParentHint.Shell);
    private static readonly ObservedProcess Worker = new(2, 20, 1, Role.Background, "B", 2, 0, false);
    private static readonly ObservedProcess Tray = Worker with { Role = Role.Tray, Label = "C", Id = 3 };
    private static StudyPoint At(int seconds, params ObservedProcess[] processes) =>
        new(DateTimeOffset.UnixEpoch.AddSeconds(seconds), processes, true, 0, "1.0");
    private static ObservationRun Run(params StudyPoint[] points)
    {
        var run = new ObservationRun();
        foreach (var p in points) run.Add(p);
        return run;
    }
    [Theory]
    [InlineData("chrome.exe", FieldGuide.Browser)]
    [InlineData("msedge.exe", FieldGuide.Browser)]
    [InlineData("firefox.exe", FieldGuide.Browser)]
    [InlineData("vlc.exe", FieldGuide.Playback)]
    [InlineData("douyin.exe", FieldGuide.Playback)]
    [InlineData("cloudmusic.exe", FieldGuide.Playback)]
    [InlineData("Weixin.exe", FieldGuide.Messenger)]
    [InlineData("QQ.exe", FieldGuide.Messenger)]
    [InlineData("BaiduNetdisk.exe", FieldGuide.Transfer)]
    [InlineData("Steam.exe", FieldGuide.GameLibrary)]
    [InlineData("WPS.exe", FieldGuide.Office)]
    [InlineData("Creative Cloud.exe", FieldGuide.Creative)]
    [InlineData("Code.exe", FieldGuide.Editor)]
    [InlineData("notchrome.exe", FieldGuide.General)]
    public void GuideOnlyChangesQuestions(string file, FieldGuide guide)
    {
        var card = A with { Components = [new(file, Role.Main, "Main")] };
        var report = ApplicationStudy.Describe(card, [], null);
        var plan = ObservationPlan.For(card, report, UsageGoal.PreferQuiet);
        Assert.Equal(guide, plan.Guide);
        Assert.Equal(StudyAdvice.ValidateIdentity, report.Advice);
        Assert.NotEmpty(plan.Question);
    }
    [Fact]
    public void GoalsOnlyEndSingleFollowInExplicitlySupportedStates()
    {
        foreach (var goal in Enum.GetValues<UsageGoal>())
        foreach (var phase in Enum.GetValues<RunPhase>())
            Assert.Equal((goal, phase) is (UsageGoal.PreferQuiet, RunPhase.BackgroundOnly or RunPhase.Empty)
                or (UsageGoal.Observe, RunPhase.Empty), ObservationPlan.EndSingleFollow(goal, phase));
    }
    [Fact]
    public void PauseAndClockRegressionBreakEvenShortContinuity()
    {
        foreach (bool pause in new[] { true, false })
        {
            var series = new StudySeries();
            foreach (var point in new[] { At(0, Main), At(5), At(10), At(15, Main), At(20) }) series.Add(point);
            if (pause) series.BreakContinuity(); else series.Add(At(19));
            series.Add(At(25)); series.Add(At(30));
            Assert.Equal(1, series.Behavior.Facts.Empty);
            Assert.False(series.Run.Finished);
            series.Add(At(35, Main)); series.Add(At(40)); series.Add(At(45));
            Assert.True(series.Run.Finished);
            Assert.Equal(2, series.Behavior.Facts.Empty);
        }
    }
    [Fact]
    public void DossierSeparatesDeclaredObservedAndPreviouslySaved()
    {
        var d = ApplicationStudy.Describe(A, StudyExample.Shelf(), At(1, Worker, Main), new BehaviorFacts(4));
        Assert.Equal(StudyAdvice.ReviewSharing, d.Advice);
        Assert.Contains(new StudyEvidence(EvidenceBasis.Declaration, StudyFinding.Background, 1), d.Evidence);
        Assert.Contains(new StudyEvidence(EvidenceBasis.Snapshot, StudyFinding.Background, 1), d.Evidence);
        Assert.Contains(new StudyEvidence(EvidenceBasis.SavedSummary, StudyFinding.Clear, 4), d.Evidence);
        Assert.Contains(new StudyEvidence(EvidenceBasis.Declaration, StudyFinding.SharedService, 1), d.Evidence);
        Assert.Equal("A", d.Links.Single(l => l.ParentInSnapshot).Parent);
    }
    [Fact]
    public void PidReuseAndAmbiguityAreNotParentEvidence()
    {
        foreach (var p in new[] { At(1, Worker, Main with { Created = 21 }), At(1, Main, Worker, Main with { Created = 4 }) })
            Assert.DoesNotContain(ApplicationStudy.Describe(A, [], p).Links, link => link.ParentInSnapshot);
    }
    [Fact]
    public void MismatchBlocksRecentEvidenceAndLinks()
    {
        foreach (var p in new[] { At(1, Worker) with { Version = "2" }, At(1, Worker) with { Complete = false }, At(1, Worker) with { Version = null } })
        {
            var d = ApplicationStudy.Describe(A, [], p, new(4), new(1, 8));
            Assert.Empty(d.Links);
            Assert.DoesNotContain(d.Evidence, e => e.Basis is EvidenceBasis.Snapshot or EvidenceBasis.Series);
            Assert.Equal(StudyAdvice.ValidateIdentity, d.Advice);
        }
    }
    [Fact]
    public void MoreThanOneProcessDoesNotMeanMoreThanOneUserLaunch()
    {
        var processes = Enumerable.Range(1, 9).Select(i => Main with { Id = i }).ToArray();
        var d = ApplicationStudy.Describe(A, [], At(1, processes));
        Assert.Contains(new StudyEvidence(EvidenceBasis.Snapshot, StudyFinding.MultipleMain, 9), d.Evidence);
        var run = Run(At(0), At(5, processes), At(10, processes[2..]));
        Assert.Equal(1, run.Cycles);
        Assert.Equal(StartClue.ShellParent, run.Clue);
        Assert.Equal(TimeSpan.FromSeconds(5), run.ArrivalDelay);
    }
    [Fact]
    public void VersionedCardRejectsDuplicateAndCompositeRoles()
    {
        var json = Encoding.UTF8.GetString(A.Encode());
        foreach (string text in new[] { json.Replace("\"Schema\":", "\"Schema\": 1, \"Schema\":"), json.Replace("\"Main\"", "\"Main, Tray\"") })
        {
            Assert.NotEqual(json, text);
            Assert.Throws<InvalidDataException>(() => StudyRule.Decode(Encoding.UTF8.GetBytes(text)));
        }
    }
    [Fact]
    public void ExitNeedsStableEmptyAndReopenInvalidatesOldCompletion()
    {
        var run = Run(At(0), At(5, Main), At(10, Tray), At(15), At(19));
        Assert.False(run.Finished);
        run.Add(At(20));
        Assert.True(run.Finished);
        run.Add(At(25, Main));
        Assert.Equal(StartClue.Reopened, run.Clue);
        run.Add(At(30));
        Assert.False(run.Finished);
        Assert.Equal(2, run.Cycles);
    }
    [Fact]
    public void MissingVersionClockOrPowerBoundaryCannotFinish()
    {
        foreach (var gap in new[] { At(9), At(31), At(15) with { Version = "2.0" }, At(15) with { Complete = false } })
        {
            var run = Run(At(5, Main), At(10), gap);
            Assert.Equal(RunPhase.Interrupted, run.Phase);
            run.Add(At(35)); run.Add(At(40));
            Assert.False(run.Finished);
        }
    }
    [Fact]
    public void SyncAndPersistentServicesAreNotEmpty()
    {
        var run = Run(At(0, Worker), At(5, Worker, Main), At(10, Worker), At(15, Worker));
        Assert.True(run.StartedWithBackground);
        Assert.Equal(RunPhase.BackgroundOnly, run.Phase);
        run.Add(At(20, Worker with { Created = 25 }));
        Assert.Equal(RunPhase.Settling, run.Phase);
        run.Add(At(25, Tray));
        Assert.Equal(RunPhase.InTray, run.Phase);
        Assert.False(run.Finished);
    }
    [Fact]
    public void ReplacementAndAutoRestartAreNotUserIntent()
    {
        var run = Run(At(0, Main), At(5, Main with { Created = 22 }));
        Assert.Equal(StartClue.Replacement, run.Clue);
        run.Add(At(10)); run.Add(At(15, Main with { Created = 32 }));
        Assert.Equal(StartClue.Reopened, run.Clue);
        Assert.False(run.Finished);
    }
    [Theory]
    [InlineData(0, 0, 0, 0, StudyAdvice.ContinueSampling)]
    [InlineData(2, 0, 0, 0, StudyAdvice.PreferObservation)]
    [InlineData(2, 1, 0, 0, StudyAdvice.PreserveWork)]
    [InlineData(3, 0, 1, 0, StudyAdvice.CheckActivation)]
    [InlineData(3, 0, 0, 1, StudyAdvice.CheckActivation)]
    public void HistoryPrioritizesReinspection(int clear, int persists, int returns, int login, StudyAdvice expected) =>
        Assert.Equal(expected, ApplicationStudy.Describe(A, [], At(0), new(clear, persists, returns, login)).Advice);
}

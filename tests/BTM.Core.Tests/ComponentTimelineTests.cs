using BTM.Core;
using Xunit;

public sealed class ComponentTimelineTests
{
    private static readonly StudyRule A = StudyExample.Cards()[0];
    private static readonly ObservedProcess Main = new(1, 10, 0, Role.Main, "播放器", 0, 0, true);
    private static readonly ObservedProcess Worker = new(2, 20, 1, Role.Background, "缓存组件", 0, 0, false);
    private static StudyPoint At(int seconds, params ObservedProcess[] processes) =>
        new(DateTimeOffset.UnixEpoch.AddSeconds(seconds), processes, true, 0, "1.0");
    private static ComponentReport Trace(params StudyPoint[] points)
    {
        var trace = new LifecycleTrace(A);
        foreach (var p in points) trace.Add(p);
        return trace.Inspect(A, [], points[^1])!;
    }
    [Fact]
    public void PerProgramCountsAndPerFrameEdgesAreDifferent()
    {
        var other = Worker with { Id = 3 };
        var report = Trace(At(0), At(5, Main), At(10, Main, Worker, other), At(15, Main, Worker, other), At(20, Worker), At(25, Worker));
        Assert.Equal(new Relationship(1, 2, 2, 2), Assert.Single(report.Edges));
        var node = report.Nodes[1];
        Assert.Equal(1, node.Arrivals);
        Assert.Equal(4, node.Samples);
        Assert.Equal(2, node.WithMain);
        Assert.Equal(2, node.AfterMain);
        Assert.Contains(ComponentBehavior.Delayed, node.Behavior);
        Assert.Contains(ComponentBehavior.Outlasted, node.Behavior);
        Assert.Contains(ComponentReview.PreserveWork, node.Review);
    }
    [Fact]
    public void BaselineIsNotAStartOrNewArrival()
    {
        var r = Trace(At(0, Worker, Main), At(5, Main, Worker));
        Assert.Equal(new Relationship(1, 2, 2, 0), Assert.Single(r.Edges));
        Assert.All(r.Nodes, n => Assert.Equal(0, n.Arrivals));
    }
    [Fact]
    public void SameImageChildrenAreNotAnotherApp()
    {
        var report = Trace(At(0, Main, Main with { Id = 2, Created = 11, Parent = 1 }));
        Assert.Equal(new Relationship(1, 1, 1, 0), Assert.Single(report.Edges));
        Assert.Contains(ComponentBehavior.SameImageChildren, report.Nodes[0].Behavior);
        Assert.Contains(ComponentBehavior.NotSeen, report.Nodes[1].Behavior);
    }
    [Fact]
    public void LaterOrEqualParentAndMissingParentAreNotLinks()
    {
        foreach (var p in new[] { At(0, Worker), At(0, Worker, Main with { Created = 20 }), At(0, Worker, Main with { Created = 21 }) })
            Assert.Empty(Trace(p).Edges);
    }
    [Fact]
    public void ReplacementDoesNotInheritPersistence()
    {
        var other = Worker with { Created = 21 };
        var report = Trace(At(0, Main, Worker), At(5, Worker), At(10, other), At(15, other));
        Assert.Contains(ComponentBehavior.Replaced, report.Nodes[1].Behavior);
        Assert.DoesNotContain(ComponentBehavior.Outlasted, report.Nodes[1].Behavior);
        Assert.Contains(ComponentReview.CheckRestart, report.Nodes[1].Review);
    }
    [Fact]
    public void PreexistingAndReturnedDoNotImplyContinuousSurvival()
    {
        var r = Trace(At(0, Worker), At(5, Main), At(10), At(15, Worker with { Created = 30 }));
        Assert.Contains(ComponentBehavior.BeforeMain, r.Nodes[1].Behavior);
        Assert.Contains(ComponentBehavior.Returned, r.Nodes[1].Behavior);
        Assert.DoesNotContain(ComponentBehavior.Outlasted, r.Nodes[1].Behavior);
    }
    [Fact]
    public void IncompleteIdentityBreaksAndNeverSplicesEdges()
    {
        foreach (var bad in new[] { At(6) with { Complete = false }, At(6) with { Version = "new" }, At(6, Main, Main),
            At(6, Worker with { Parent = 4 }), At(6, Main with { Label = "unknown" }), At(6, Main with { Id = 2, Created = 20 }),
            At(6) with { ComponentSignals = [new(1, 0, []), new(1, 1, [])] }, At(26), At(5), At(4) })
        {
            var t = new LifecycleTrace(A);
            t.Add(At(5, Main, Worker)); t.Add(bad);
            Assert.Null(t.Inspect(A, [], bad));
            var now = At(30, Worker);
            t.Add(now);
            var report = t.Inspect(A, [], now)!;
            Assert.Equal(1, report.Frames);
            Assert.Empty(report.Edges);
            Assert.Equal(0, report.Nodes[1].AfterMain);
        }
    }
    [Fact]
    public void EqualTotalLoginCountsCanHideAComponentChange()
    {
        var p = At(0, Worker) with { Enabled = 1, ComponentSignals = [new(1, 1, []), new(2, 0, [PurposeHint.Update])] };
        var q = At(5, Worker) with { Enabled = 1, ComponentSignals = [new(1, 0, []), new(2, 1, [PurposeHint.Transfer])] };
        var report = Trace(p, q);
        Assert.All(report.Nodes, n => Assert.True(n.LoginChanged));
        Assert.Contains(ComponentReview.CheckLogin, report.Nodes[0].Review);
        Assert.Contains(ComponentReview.VerifyPurpose, report.Nodes[1].Review);
        Assert.Contains(ComponentReview.CheckTask, report.Nodes[1].Review);
        Assert.All(Trace(p, At(2), q).Nodes, n => Assert.False(n.LoginChanged));
    }
    [Fact]
    public void OnlyExactCurrentCardAndSampleMayQueryTheTrace()
    {
        var p = At(0, Worker);
        var t = new LifecycleTrace(A); t.Add(p);
        Assert.Null(t.Inspect(A with { Name = "changed" }, [], p));
        Assert.Null(t.Inspect(A, [], At(0, Worker)));
        t.Break(); Assert.Null(t.Inspect(A, [], p));
    }
    [Fact]
    public void SharedPathIsNotProofOfASharedInstance()
    {
        var b = A with { Components = [new("other.exe", Role.Main, "other"), new("HELPER.EXE", Role.Tray, "tray")] };
        var other = Worker with { Role = Role.Tray, Label = "tray" };
        Assert.Equal([2], ComponentContext.CommonInstances(A, At(0, Worker), b, At(5, other)));
        foreach (var p in new[] { At(6, other), At(4, other with { Created = 60 }), At(4, other with { Id = 7 }),
            At(4, other) with { Version = "other" }, At(4, other) with { Complete = false }, At(4, other, other) })
            Assert.Empty(ComponentContext.CommonInstances(A, At(0, Worker), b, p));
        Assert.Empty(ComponentContext.CommonInstances(A, At(0, Worker), b with { Folder = "Elsewhere" }, At(1, other)));
    }
    [Theory]
    [InlineData("AppUpdater.exe", PurposeHint.Update)]
    [InlineData("CrashReport.exe", PurposeHint.Diagnostics)]
    [InlineData("FileSync.exe", PurposeHint.Transfer)]
    [InlineData("uninstall.exe", PurposeHint.Installation)]
    [InlineData("音视频播放", PurposeHint.Media)]
    [InlineData("NotificationHost", PurposeHint.Notifications)]
    [InlineData("gpu.exe", PurposeHint.Rendering)]
    public void ResourceKeywordsRemainHints(string word, PurposeHint hint) => Assert.Equal([hint], ComponentContext.Hints(null, word));
    [Fact]
    public void NoBroadSubstringMatchingOrRawDescriptionEcho()
    {
        Assert.Empty(ComponentContext.Hints("async.exe", "immediate"));
        Assert.Empty(ComponentContext.Hints(null, new string('x', 256) + " 更新"));
        Assert.Equal(2, ComponentContext.Hints("Updater.exe", "同步更新").Length);
    }
    [Fact]
    public void DriftIsPathKeyedNotPositionKeyed()
    {
        var b = A with { Components = [new("HELPER.EXE", Role.Tray, "new"), A.Components[0], new("third.exe", Role.Background, "C")],
            Version = "2.0", Services = ["Other"] };
        Assert.Equal(new CardDelta(false, true, 1, 0, 1, 1, 1, 1, true), CardDelta.Compare(A, b));
        Assert.False(CardDelta.Compare(A, A).RestartEvidence);
        Assert.Equal(2, CardDelta.Compare(A, A with { Publisher = "new" }).Removed);
    }
}

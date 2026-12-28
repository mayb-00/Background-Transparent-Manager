using BTM.Core;
using Xunit;

public class ExitStudyTests
{
    private static readonly OfflineProfile P = new("book", "Book", "Book", "1", "1", "Check", "", "peer.exe",
        new[] { "main.exe", "parent.exe", "child.exe", "peer.exe" }.Select(s => new ImageStamp(s, "Signed", new string('A', 64))).ToArray(),
        new string('A', 64), new string('A', 64), "1") { Pair = new("parent.exe", "child.exe") };
    private static readonly DeskPin[] Group = [new(10, 100, "parent.exe", 0, 0, 9), new(11, 110, "child.exe", 0, 0, 10), new(12, 105, "peer.exe", 0, 0, 9)];
    [Fact] public void PassiveFollowDoesNotRequireOrSupplyAnIdleStatement()
    {
        var observer = new UseWatch(P, [Main]);
        Assert.Equal(UseStep.Watching, observer.FollowUser(0, [Main]));
        Assert.Equal(UseStep.CheckTray, observer.FollowUser(100, [Main with { Window = 0, WindowThread = 0 }]));
        Assert.Equal(UseStep.Settling, observer.FollowUser(200, []));
        Assert.Equal(UseStep.Retain, observer.FollowUser(300, [Main with { Created = 45 }]));
        Assert.Equal(UseStep.Retain, observer.FollowUser(6000, []));
        var another = new UseWatch(P, [Main]);
        Assert.Equal(UseStep.Settling, another.FollowUser(1, []));
        Assert.Equal(UseStep.Empty, another.FollowUser(5001, []));
    }

    private static readonly DeskPin Main = new(1, 1, "main.exe", 5, 6);

    [Fact]
    public void ParentApprovalIsNotPeerApproval()
    {
        var approval = new DeskApproval(P, "folder", DeskAction.FinishParent, Group);
        approval.Claim(P, "folder", DeskAction.FinishParent);
        Assert.Equal(Group[0], approval.ConsumeParent(Group.Reverse().ToArray(), () => true));
        Assert.Throws<InvalidOperationException>(() => approval.ConsumeResidual([Group[2]], () => true));
        Assert.Null(P.Pair!.Select(P, [Group[2]]));
        Assert.False(DeskApproval.CanFinish(P, Group));
        Assert.True(DeskApproval.CanFinish(P, [Group[2]]));
    }

    [Fact]
    public void ParentRequiresClosedExactGraphAndNewReviewAfterFailure()
    {
        foreach (var bad in new DeskPin[][] { [.. Group, Main], [Group[0], Group[2]], [Group[0], Group[1], Group[2] with { Window = 1 }],
            [Group[0], Group[1] with { Parent = 12 }, Group[2]], [Group[0], Group[1] with { Created = 99 }, Group[2]],
            [Group[0], Group[1], Group[2] with { Parent = 8 }],
            [Group[0] with { Parent = 0 }, Group[1], Group[2] with { Parent = 0 }],
            [Group[0], Group[1], Group[2] with { Parent = 10 }] }) Assert.Null(P.Pair!.Select(P, bad));
        var approval = new DeskApproval(P, "folder", DeskAction.FinishParent, Group);
        approval.Claim(P, "folder", DeskAction.FinishParent);
        Assert.Throws<InvalidOperationException>(() => approval.ConsumeParent(Group, () => false));
        Assert.Throws<InvalidOperationException>(() => approval.ConsumeParent(Group, () => true));
    }

    [Fact]
    public void WatchRequiresTwoSeparateEmptiesAndDoesNotReclaimLostInstances()
    {
        var w = new UseWatch(P, [Main, .. Group]);
        Assert.Equal(UseStep.Watching, w.Observe(0, [Main], true));
        Assert.Equal(UseStep.CheckTray, w.Observe(1, [Main with { Window = 0, WindowThread = 0 }], true));
        Assert.Equal(UseStep.Settling, w.Observe(2, [], true));
        Assert.Equal(UseStep.Settling, w.Observe(5001, [], true));
        Assert.Equal(UseStep.Empty, w.Observe(5002, [], true));
        var second = new UseWatch(P, [Main, .. Group]);
        second.Observe(1, [Main], true);
        Assert.Equal(UseStep.Retain, second.Observe(2, Group, true));
        Assert.Equal(UseStep.Retain, second.Observe(3, [], true));
    }

    [Fact]
    public void UnknownWorkMissingEvidenceAndTimeoutProtect()
    {
        foreach (bool? flag in new bool?[] { false, null }) Assert.Equal(UseStep.Retain, new UseWatch(P, [Main]).Observe(1, [], flag));
        Assert.Equal(UseStep.Retain, new UseWatch(P, [Main]).Observe(1, null, true));
        Assert.Equal(UseStep.Retain, new UseWatch(P, [Main]).Observe(1, [Main with { Created = 2 }], true));
        Assert.Equal(UseStep.Expired, new UseWatch(P, [Main]).Observe(90000, [], true));
        Assert.Equal(UseStep.ReviewResidual, new UseWatch(P, Group).Observe(0, Group, true));
    }

    [Fact]
    public void ManualCloseCannotDispatchEvenOnAnIdenticalWindow()
    {
        var profile = P with { ManualClose = true };
        var ticket = new DeskApproval(profile, "folder", DeskAction.CloseWindow, [Main]);
        ticket.Claim(profile, "folder", DeskAction.CloseWindow);
        Assert.Throws<InvalidOperationException>(() => ticket.Consume([Main]));
    }

    [Theory]
    [InlineData(true, true, "Stopped", 0, true)]
    [InlineData(true, true, "Stopped", 1, false)]
    [InlineData(false, true, "Stopped", 0, false)]
    [InlineData(true, false, "Stopped", 0, false)]
    [InlineData(true, true, "Stop Pending", 0, false)]
    [InlineData(true, true, "Running", 2, false)]
    public void OnlyDedicatedConfirmedInactiveServicePasses(bool dedicated, bool matches, string state, int pid, bool expected) =>
        Assert.Equal(expected, ServiceBoundary.Inactive(dedicated, matches, state, pid));
}

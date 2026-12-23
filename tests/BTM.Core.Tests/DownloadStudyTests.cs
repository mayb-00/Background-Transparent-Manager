using BTM.Core;
using Xunit;
using static BTM.Core.TransferState;
using static BTM.Core.DownloadFinding;

public class DownloadStudyTests
{
    private static DownloadFrame Frame(int second, int windows, params TransferState[] slots) =>
        new(TimeSpan.FromSeconds(second), windows, true, slots);
    private static DownloadStudy Open()
    {
        var study = new DownloadStudy();
        Assert.Equal(WindowPresent, study.Observe(Frame(0, 1)));
        return study;
    }
    [Fact]
    public void NoWindowAtFirstIsNotAnExit()
    {
        var study = new DownloadStudy();
        for (int i = 0; i < 10; i++) Assert.Equal(NoWindowBaseline, study.Observe(Frame(i, 0)));
    }
    [Fact]
    public void EmptyScopeAndCompletionAreDifferent()
    {
        var study = Open();
        for (int i = 1; i < 6; i++) Assert.Equal(Settling, study.Observe(Frame(i, 0)));
        Assert.Equal(NoTrackedDownloads, study.Observe(Frame(6, 0)));
        Assert.Equal(Receiving, study.Observe(Frame(7, 0, Active)));
        Assert.Equal(Settling, study.Observe(Frame(8, 0, Complete)));
        Assert.Equal(Settling, study.Observe(Frame(11, 0, Complete)));
        Assert.Equal(TrackedDownloadsComplete, study.Observe(Frame(13, 0, Complete)));
        Assert.Equal(Returned, study.Observe(Frame(14, 1, Complete)));
        Assert.Equal(Settling, study.Observe(Frame(15, 0, Complete)));
    }
    [Fact]
    public void ConcurrentFixtureStatesDoNotOverrideAPause()
    {
        var s = Open();
        Assert.Equal(Receiving, s.Observe(Frame(1, 0, Active)));
        Assert.Equal(DownloadFinding.Paused, s.Observe(Frame(2, 0, TransferState.Paused)));
        Assert.Equal(DownloadFinding.Paused, s.Observe(Frame(3, 0, TransferState.Paused, Active)));
        Assert.Equal(DownloadFinding.Paused, s.Observe(Frame(4, 0, TransferState.Paused, Complete)));
        Assert.Equal(Receiving, s.Observe(Frame(5, 0, Active, Complete)));
        Assert.Equal(Settling, s.Observe(Frame(6, 0, Complete, Complete)));
        Assert.Equal(Receiving, s.Observe(Frame(7, 0, Complete, Complete, Active)));
        Assert.Equal(NeedsAttention, s.Observe(Frame(8, 0, Complete, Complete, Canceled)));
    }
    [Fact]
    public void EveryCombinationWithOutstandingWorkBlocksCompletion()
    {
        int count = 0;
        foreach (var a in Enum.GetValues<TransferState>())
        foreach (var b in Enum.GetValues<TransferState>())
        foreach (var c in Enum.GetValues<TransferState>())
        {
            var s = Open();
            for (int i = 1; i <= 6; i++) s.Observe(Frame(i, 0, a, b, c));
            Assert.Equal(a == Complete && b == Complete && c == Complete, s.Read(TimeSpan.FromSeconds(6)) == TrackedDownloadsComplete);
            count++;
        }
        Assert.Equal(343, count);
    }
    [Fact]
    public void MissingOrContradictoryEvidenceClosesSegment()
    {
        foreach (var frame in new[] { Frame(2, 0), Frame(2, 0, Active), Frame(2, 0, Unknown), Frame(2, 0, (TransferState)42),
            Frame(2, -1, Complete), Frame(2, 0, Complete) with { ScopeComplete = false }, Frame(5, 0, Complete),
            Frame(1, 0, Complete), Frame(2, 0, Enumerable.Repeat(Complete, 129).ToArray()) })
        {
            var s = Open(); s.Observe(Frame(1, 0, Complete));
            Assert.Equal(Unverified, s.Observe(frame));
            Assert.Equal(Unverified, s.Observe(Frame(6, 1)));
        }
    }
    [Fact]
    public void OldSnapshotsExpireEvenIfFinal()
    {
        var s = Open();
        for (int i = 1; i <= 6; i++) s.Observe(Frame(i, 0, Complete));
        Assert.Equal(TrackedDownloadsComplete, s.Read(TimeSpan.FromSeconds(9)));
        Assert.Equal(Unverified, s.Read(TimeSpan.FromMilliseconds(9001)));
        Assert.Equal(Unverified, s.Read(TimeSpan.FromSeconds(6)));
    }
}

using BTM.Core;
using Xunit;

public class ActivityReviewTests
{
    private readonly Guid session = Guid.NewGuid();
    private TaskFact Download => new(session, TaskDomain.Download, TaskSignal.Clear, SignalSource.Application, 50);
    private ActivityReview Read(params TaskFact[] facts) => ActivityReview.Assess(session, 100, [TaskDomain.Download], facts);

    [Fact]
    public void StaleMissingAndMixedSessionsNeverProveIdle()
    {
        Assert.Equal(ActivityState.Unknown, Read().State);
        Assert.Equal(ActivityState.Conflict, Read(Download with { Session = Guid.NewGuid() }).State);
        Assert.Equal(ActivityState.Conflict, Read(Download with { Ms = 101 }).State);
        Assert.Equal(ActivityState.Conflict, Read(Download with { Source = SignalSource.AudioSession }).State);
        Assert.Equal(ActivityState.Conflict, Read(Download, Download with { Signal = TaskSignal.Active }).State);
        Assert.Equal(ActivityState.Unknown, ActivityReview.Assess(session, 3050, [TaskDomain.Download], [Download]).State);
        Assert.Equal(ActivityState.IdleConfirmed, ActivityReview.Assess(session, 3049, [TaskDomain.Download], [Download]).State);
        Assert.Equal(ActivityState.Unknown, ActivityReview.Assess(session, 100, [TaskDomain.Download, TaskDomain.Export], [Download]).State);
        Assert.Equal(ActivityState.BackgroundRequired, ActivityReview.Assess(session, 100, [TaskDomain.Download], [Download], true).State);
    }

    [Fact]
    public void PauseIsNotCompletionAndSilenceIsNotIdle()
    {
        Assert.Equal(ActivityState.BackgroundRequired, Read(Download with { Signal = TaskSignal.Paused }).State);
        Assert.Equal(ActivityState.Settling, Read(Download with { Signal = TaskSignal.Finishing }).State);
        Assert.Equal(ActivityState.Active, Read(Download with { Signal = TaskSignal.Active }).State);
        Assert.Equal(ActivityState.Unknown, ActivityReview.FromAudio(session, 3000, session, 0, new(AudioFact.Render)).State);
        Assert.Equal(ActivityState.Conflict, ActivityReview.FromAudio(session, 100, Guid.NewGuid(), 0, new(AudioFact.Render)).State);
        Assert.Equal(ActivityState.Unknown, ActivityReview.Assess(session, 100, null!, []).State);
        Assert.Equal(ActivityState.Conflict, Read([null!]).State);
        foreach (var audio in Enum.GetValues<AudioFact>())
        {
            var result = ActivityReview.FromAudio(session, 2999, session, 0, new(audio));
            Assert.Equal(audio is AudioFact.NoActiveSessionSeen or AudioFact.Unknown ? ActivityState.Unknown : ActivityState.Active, result.State);
            Assert.False(result.ActionAuthorized);
        }
    }

    [Fact]
    public void BrowserSnapshotIsNotFinalTaskClearance()
    {
        ActivityState State(params TransferState[] slots) => Read(ActivityReview.Transfers(session, new(TimeSpan.Zero, 1, true, slots))).State;
        Assert.Equal(ActivityState.Unknown, State());
        Assert.Equal(ActivityState.Active, State(TransferState.Active, TransferState.Paused));
        Assert.Equal(ActivityState.BackgroundRequired, State(TransferState.Paused));
        Assert.Equal(ActivityState.BackgroundRequired, State(TransferState.Complete, TransferState.Resumable));
        Assert.Equal(ActivityState.Settling, State(TransferState.Complete));
        Assert.Equal(ActivityState.Unknown, State(TransferState.Interrupted));
        Assert.Equal(ActivityState.Conflict, Read(Download with { Source = SignalSource.DownloadApi }).State);
    }

    [Fact]
    public void EveryDeclaredDomainNeedsFreshPositiveCoverage()
    {
        var scope = Enum.GetValues<TaskDomain>();
        var facts = scope.Select(d => new TaskFact(session, d, TaskSignal.Clear, SignalSource.Application, 1)).ToArray();
        for (int mask = 0; mask < 1 << scope.Length; ++mask)
        {
            var subset = facts.Where((_, i) => (mask & (1 << i)) != 0).ToArray();
            var result = ActivityReview.Assess(session, 1, scope, subset);
            Assert.Equal(subset.Length == scope.Length ? ActivityState.IdleConfirmed : ActivityState.Unknown, result.State);
            Assert.False(result.ActionAuthorized);
        }
    }
}

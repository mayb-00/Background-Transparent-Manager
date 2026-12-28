using BTM.Core;
using Xunit;

namespace BTM.Core.Tests;

public class PlaybackStudyTests
{
    private readonly MediaPoint start = new(Guid.NewGuid(), Guid.NewGuid(), 100, 1000, 9000, false, false, true);

    [Fact] public void ClockProgressIsNotAnAudioOrIdleClaim()
    {
        var fact = PlaybackStudy.Observe(start, start with { Ms = 300, PositionMs = 1200 });
        Assert.Equal(TaskSignal.Active, fact.Signal);
        ActivityReview Review(TaskFact f, long ms = 300) => ActivityReview.Assess(start.Session, ms, [TaskDomain.Playback], [f]);
        Assert.Equal(ActivityState.Active, Review(fact).State);
        Assert.Equal(ActivityState.Unknown, Review(fact, 3100).State);
        Assert.Equal(ActivityState.Conflict, Review(fact with { Signal = TaskSignal.Clear }).State);
        Assert.Equal(ActivityState.Conflict, Review(fact with { Source = SignalSource.AudioSession }).State);
        Assert.False(Review(fact).ActionAuthorized);
    }

    [Fact] public void PreloadPauseAndEndAreDifferentEvenWithTheSameAudioSession()
    {
        TaskSignal Frozen(MediaPoint p) => PlaybackStudy.Observe(p, p with { Ms = 450 }).Signal;
        var paused = start with { Paused = true };
        Assert.Equal(TaskSignal.Unknown, Frozen(paused with { PositionMs = 0, Started = false }));
        Assert.Equal(TaskSignal.Paused, Frozen(paused));
        Assert.Equal(TaskSignal.Unknown, Frozen(start));
        Assert.Equal(TaskSignal.Finishing, Frozen(paused with { Ended = true, PositionMs = 9000 }));
        Assert.Equal(TaskSignal.Unknown, Frozen(paused with { Ended = true }));
        Assert.Equal(TaskSignal.Unknown, Frozen(start with { PositionMs = 9000, Ended = true }));
    }

    [Theory]
    [InlineData(99, 100, TaskSignal.Unknown)]
    [InlineData(100, 1, TaskSignal.Unknown)]
    [InlineData(100, 99, TaskSignal.Unknown)]
    [InlineData(100, 100, TaskSignal.Active)]
    [InlineData(200, 100, TaskSignal.Active)]
    [InlineData(201, 100, TaskSignal.Unknown)]
    [InlineData(200, 301, TaskSignal.Unknown)]
    public void TinyClockChangesAreNotProofOfPlayback(int ms, int delta, TaskSignal expected) =>
        Assert.Equal(expected, PlaybackStudy.Observe(start, start with { Ms = start.Ms + ms, PositionMs = start.PositionMs + delta }).Signal);

    [Fact] public void ChangesCannotBeSplicedIntoStablePlayback()
    {
        var next = start with { Ms = 400, PositionMs = 1295 };
        foreach (var invalid in new[] { next with { Session = Guid.NewGuid() }, next with { Item = Guid.NewGuid() },
            next with { Ms = 3100 }, next with { Ms = 99 }, next with { PositionMs = 8000 }, next with { PositionMs = 200 },
            next with { DurationMs = 9100 }, next with { Paused = true }, next with { Started = false }, next with { Ended = true } })
            Assert.Equal(TaskSignal.Unknown, PlaybackStudy.Observe(start, invalid).Signal);
    }
}

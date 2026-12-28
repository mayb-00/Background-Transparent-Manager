using BTM.Core;
using Xunit;

namespace BTM.Core.Tests;

public class PlaybackGroupTests
{
    readonly Guid session = Guid.NewGuid(), a = Guid.NewGuid(), b = Guid.NewGuid();
    MediaPair Pair(Guid id, TaskSignal signal)
    {
        var point = new MediaPoint(session, id, 0, signal == TaskSignal.Finishing ? 7000 : 1000, 7000,
            signal != TaskSignal.Active, signal == TaskSignal.Finishing, signal != TaskSignal.Unknown);
        return new(point, point with { Ms = 250, PositionMs = signal == TaskSignal.Active ? 1250 : point.PositionMs });
    }

    [Fact] public void IndependentItemsAreNotConflictingReportsOfOneItem()
    {
        TaskSignal[] values = [TaskSignal.Active, TaskSignal.Paused, TaskSignal.Unknown, TaskSignal.Finishing];
        ActivityState[] states = [ActivityState.Active, ActivityState.BackgroundRequired, ActivityState.Unknown, ActivityState.Settling];
        for (int i = 0; i < values.Length; i++)
        for (int j = 0; j < values.Length; j++)
        {
            var x = Pair(a, values[i]); var y = Pair(b, values[j]);
            var r = PlaybackGroup.Review(session, 250, [a, b], [x, y]);
            Assert.Equal(states[Math.Min(i, j)], r.State);
            Assert.Equal(r, PlaybackGroup.Review(session, 250, [a, b], [y, x]));
            Assert.Equal(r, PlaybackGroup.Review(session, 250, [b, a], [x, y]));
            Assert.False(r.ActionAuthorized);
        }
    }

    [Fact] public void FreshButReplacedOrDuplicateItemsAreNotReusable()
    {
        var old = Pair(a, TaskSignal.Paused); var end = Pair(b, TaskSignal.Finishing);
        Assert.Equal(ActivityState.Conflict, PlaybackGroup.Review(session, 251, [Guid.NewGuid(), b], [old, end]).State);
        Assert.Equal(ActivityState.Conflict, PlaybackGroup.Review(session, 251, [a, b], [old, old]).State);
        Assert.Equal(ActivityState.Conflict, PlaybackGroup.Review(session, 251, [a, b], [new(old.Before, end.After)]).State);
        Assert.Equal(ActivityState.Conflict, PlaybackGroup.Review(Guid.NewGuid(), 251, [a, b], [old, end]).State);
        Assert.Equal(ActivityState.Conflict, PlaybackGroup.Review(session, 249, [a, b], [old, end]).State);
        Assert.Equal(ActivityState.Unknown, PlaybackGroup.Review(session, 3000, [a, b], [old, end]).State);
        Assert.Equal(ActivityState.Unknown, PlaybackGroup.Review(session, 251, [a, b], [end]).State);
        Assert.Equal(ActivityState.Unknown, PlaybackGroup.Review(session, 251, [], []).State);
        Assert.Equal(ActivityState.Conflict, PlaybackGroup.Review(session, 251, [a, a], [old]).State);
        var active = Pair(b, TaskSignal.Active);
        Assert.Equal(ActivityState.Conflict, PlaybackGroup.Review(session, 251, [Guid.NewGuid(), b], [active, old]).State);
        Assert.Equal(ActivityState.BackgroundRequired, PlaybackGroup.Review(session, 2999, [a, b], [old]).State);
    }

    [Fact] public void MaximumRosterCanOnlySettleWhenAllItemsFinish()
    {
        var roster = Enumerable.Range(0, 33).Select(_ => Guid.NewGuid()).ToArray();
        var pairs = roster.Select(id => Pair(id, TaskSignal.Finishing)).ToArray();
        var full = PlaybackGroup.Review(session, 250, roster[..32], pairs[..32]);
        Assert.Equal(ActivityState.Settling, full.State);
        Assert.False(full.ActionAuthorized);
        Assert.Equal(ActivityState.Unknown, PlaybackGroup.Review(session, 250, roster[..32], pairs[..31]).State);
        Assert.Equal(ActivityState.Unknown, PlaybackGroup.Review(session, 250, roster, pairs[..32]).State);
        Assert.Equal(ActivityState.Unknown, PlaybackGroup.Review(session, 250, roster[..32], pairs).State);
    }
}

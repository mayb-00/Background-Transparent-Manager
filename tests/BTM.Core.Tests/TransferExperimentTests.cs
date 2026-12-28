using BTM.Core;
using Xunit;

public class TransferExperimentTests
{
    private static readonly TransferStep[] Steps = [new(0, TransferMove.Start), new(1, TransferMove.Start),
        new(0, TransferMove.Pause), new(1, TransferMove.Finish), new(0, TransferMove.Resume), new(0, TransferMove.Finish)];
    private static readonly TransferPoint A = new(0, TransferState.Active, 1, 8, false), B = A with { Slot = 1 },
        Paused = A with { State = TransferState.Paused }, Done = new(1, TransferState.Complete, 8, 8, true);
    private static TransferObservation[] Sample() => [new(1, [A]), new(2, [A, B]), new(3, [Paused, B]),
        new(4, [Paused, Done]), new(5, [A, Done]), new(6, [Done with { Slot = 0 }, Done])];

    [Fact]
    public void ActiveCountAndLastFinishAreInsufficient()
    {
        var result = TransferExperiment.Review(Steps, Sample());
        Assert.Equal("counterexample", result.State);
        Assert.Equal(new[] { 4 }, result.Counterexamples);
        Assert.False(result.ActionAuthorized);
        Assert.Equal("control", TransferExperiment.Review([Steps[0], Steps[1], Steps[3], Steps[5]],
            [Sample()[0], Sample()[1], Sample()[4], Sample()[5]]).State);
    }

    [Fact]
    public void CompilePredictsBothResumeOrdersWithoutGrantingAuthority()
    {
        foreach (var first in new[] { 0, 1 })
        {
            TransferStep[] proposal = [Steps[0], Steps[1], Steps[2], new(1, TransferMove.Pause),
                new(first, TransferMove.Resume), new(first, TransferMove.Finish),
                new(1 - first, TransferMove.Resume), new(1 - first, TransferMove.Finish)];
            var payload = TransferExperiment.Compile(proposal);
            Assert.Equal(payload, TransferExperiment.Compile(proposal));
            using var doc = System.Text.Json.JsonDocument.Parse(payload);
            Assert.False(doc.RootElement.GetProperty("ActionAuthorized").GetBoolean());
            var frames = doc.RootElement.GetProperty("Expected");
            Assert.Equal(8, frames.GetArrayLength());
            Assert.Equal((int)TransferState.Paused, frames[3][first].GetInt32());
            Assert.Equal((int)TransferState.Active, frames[4][first].GetInt32());
            Assert.Equal((int)TransferState.Paused, frames[4][1 - first].GetInt32());
            Assert.Equal((int)TransferState.Complete, frames[7][first].GetInt32());
        }
        Assert.Throws<InvalidDataException>(() => TransferExperiment.Compile([.. Steps, new(0, (TransferMove)100)]));
        Assert.Throws<InvalidDataException>(() => TransferExperiment.Compile([Steps[0], Steps[0], .. Steps[1..]]));
        Assert.Throws<InvalidDataException>(() => TransferExperiment.Compile(Steps[..5]));
    }

    [Fact]
    public void TwelveStepsIsAnInclusiveLimit()
    {
        TransferStep[] pair = [Steps[2], Steps[4]];
        TransferStep[] full = [Steps[0], Steps[1], .. pair, .. pair, .. pair, .. Steps[2..]];
        Assert.True(TransferExperiment.IsBounded(full));
        Assert.False(TransferExperiment.IsBounded([.. full, Steps[0]]));
        var observed = Sample();
        observed[4].Points[1] = Done with { Verified = false };
        Assert.Empty(TransferExperiment.Review(Steps, observed).Counterexamples);
    }

    [Fact]
    public void CorruptOrIncompleteEvidenceCannotYieldAnExample()
    {
        for (int i = 0; i < Steps.Length; i++)
        {
            var frames = Sample();
            frames[i] = frames[i] with { Ms = 120001 };
            Assert.Empty(TransferExperiment.Review(Steps, frames).Counterexamples);
            Assert.False(TransferExperiment.IsBounded(Steps[..i]));
        }
        foreach (var point in new[] { Paused with { Received = 2 }, Paused with { Total = 9 },
                 Paused with { Slot = 1 }, Paused with { Verified = true }, A })
        {
            var frames = Sample();
            frames[3].Points[0] = point;
            Assert.Equal("mismatch", TransferExperiment.Review(Steps, frames).State);
        }
        Assert.False(TransferExperiment.IsBounded([Steps[1], .. Steps]));
        Assert.False(TransferExperiment.IsBounded([.. Steps, Steps[5]]));
        Assert.False(TransferExperiment.IsBounded([.. Steps, new(2, TransferMove.Start)]));
    }
}

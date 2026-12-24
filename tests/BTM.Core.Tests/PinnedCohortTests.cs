using BTM.Core;
using Xunit;

public sealed class PinnedCohortTests
{
    private static PreservedInstance Worker(int pid, long birth) =>
        new(new(pid, "worker.exe", Role.Background, "Worker", @"C:\Lab\worker.exe"), birth);
    private static readonly PreservedInstance Old = Worker(1, 10), Target = Worker(2, 30), Peer = Worker(3, 40);
    private static ResidualBatch Batch() => ResidualBatch.ForPinnedCohort(20, [Old], [Old, Target, Peer], [Target], [Target]);
    private static Task Settle() => Task.CompletedTask;

    [Fact]
    public async Task SameImageSelectionIsByFullIdentityIncludingBirthNotFileOrPosition()
    {
        var old = Enumerable.Range(1, 11).Select(i => Worker(i, i)).ToArray();
        var owned = Enumerable.Range(12, 6).Select(i => Worker(i, i + 20)).ToArray();
        var all = old.Concat(owned).ToArray();
        for (int mask = 1; mask < 64; mask++)
        {
            var live = all.ToHashSet();
            var approved = owned.Where((_, i) => (mask & (1 << i)) != 0).ToArray();
            var expected = approved.ToArray();
            var batch = ResidualBatch.ForPinnedCohort(20, old, all, owned, approved);
            Array.Fill(approved, Old);
            var requests = new List<PreservedInstance>();
            var result = await batch.RunAsync(() => live.Reverse().ToArray(), p => !live.Contains(p),
                expected.Contains, (p, step) =>
                {
                    Assert.Equal(ResidualStep.RequestClose, step);
                    Assert.True(live.Remove(p)); requests.Add(p); return Task.FromResult(true);
                }, Settle, default);
            Assert.Equal(expected, requests);
            Assert.All(old, p => Assert.Contains(p, live));
            Assert.Equal(new ResidualResult(expected.Length, expected.Length, 0, 17 - expected.Length), result);
            Assert.False(result.Empty);
        }
    }

    [Fact]
    public void AmbiguousBoundaryReuseMissingBaselineAndStaleApprovalAreRejected()
    {
        foreach (var item in new[] { Worker(2, 20), Worker(1, 30), Worker(2, 19), Worker(2, 0),
            Target with { Instance = Target.Instance with { Role = Role.Main } } })
            Assert.Throws<InvalidOperationException>(() => ResidualBatch.ForPinnedCohort(20, [Old], [item], [item], [item]));
        foreach (PreservedInstance[] set in new PreservedInstance[][] { [], [Peer], [Old], [Target, Target], [Worker(2, 31)] })
            Assert.Throws<InvalidOperationException>(() => ResidualBatch.ForPinnedCohort(20, [Old], [Old, Target, Peer], [Target], set));
        Assert.Throws<InvalidOperationException>(() => ResidualBatch.ForPinnedCohort(20, [], [Old, Target], [Target], [Target]));
        Assert.Throws<InvalidOperationException>(() => ResidualBatch.ForPinnedCohort(20, [Old, Old], [Target], [Target], [Target]));
        Assert.Throws<InvalidOperationException>(() => ResidualBatch.ForPinnedCohort(20, [Old], [Old, Target], [Old], [Old]));
        Assert.Throws<InvalidOperationException>(() => ResidualBatch.ForPinnedCohort(20, [Old], [Old, Target, Worker(2, 31)], [Target], [Target]));
        var many = Enumerable.Range(1, 33).Select(i => Worker(i, i + 20)).ToArray();
        Assert.Throws<InvalidOperationException>(() => ResidualBatch.ForPinnedCohort(20, [], many, [many[0]], [many[0]]));
        Assert.Throws<InvalidOperationException>(() => ResidualBatch.ForPinnedCohort(20, [], many[..9], many[..9], [many[0]]));
    }

    [Fact]
    public async Task LostPeerOrUnexpectedNewWorkerVetoEvenDuringValidation()
    {
        foreach (PreservedInstance[] next in new PreservedInstance[][] { [Target, Peer], [Old, Target],
            [Old, Target, Worker(3, 41)], [Old, Target, Peer, Worker(4, 49)] })
        {
            bool validated = false;
            await Assert.ThrowsAsync<InvalidOperationException>(() => Batch().RunAsync(
                () => validated ? next : [Old, Target, Peer], _ => false, _ => validated = true,
                (_, _) => throw new Exception("Unexpected dispatch"), Settle, default));
            Assert.True(validated);
        }
    }

    [Fact]
    public async Task PriorPinMissingAtApprovalMustBeIndependentlyExited()
    {
        foreach (bool oldExited in new[] { false, true })
        {
            var batch = ResidualBatch.ForPinnedCohort(20, [Old], [Target, Peer], [Target], [Target]);
            int calls = 0;
            var run = batch.RunAsync(() => [Target, Peer], p => p == Old && oldExited, _ => true,
                (_, _) => Task.FromResult(++calls == 1), Settle, default);
            if (oldExited) Assert.Equal(new ResidualResult(1, 0, 1, 1), await run);
            else await Assert.ThrowsAsync<InvalidOperationException>(() => run);
            Assert.Equal(oldExited ? 1 : 0, calls);
        }
    }

    [Fact]
    public async Task ReplacementAfterFirstRequestStopsSecondAndDoesNotReselect()
    {
        var batch = ResidualBatch.ForPinnedCohort(20, [Old], [Old, Target, Peer], [Target, Peer], [Peer, Target]);
        var replacement = Worker(Target.Instance.Pid, 51);
        int requests = 0;
        await Assert.ThrowsAsync<InvalidOperationException>(() => batch.RunAsync(
            () => requests == 0 ? [Old, Target, Peer] : [Old, replacement, Peer],
            p => requests != 0 && p == Target, _ => true, (p, _) =>
            {
                requests++;
                Assert.Equal(Target, p);
                return Task.FromResult(true);
            }, Settle, default));
        Assert.Equal(1, requests);
    }

    [Fact]
    public async Task EscalationRejectedBeforeFirstDispatchAndConsumesBatch()
    {
        var batch = Batch();
        Task Run(bool escalate) => batch.RunAsync(() => throw new Exception("Unexpected refresh"), _ => false,
            _ => true, (_, _) => throw new Exception("Unexpected dispatch"), Settle, default, escalate);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Run(true));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Run(false));
    }
}

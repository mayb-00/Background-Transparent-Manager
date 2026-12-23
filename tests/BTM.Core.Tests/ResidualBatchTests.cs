using BTM.Core;
using Xunit;

public sealed class ResidualBatchTests
{
    private static PreservedInstance Item(int i) => new(new(i, $"{i}.exe", Role.Background, "Fixture", $@"C:\Fixture\{i}.exe"), 1000 + i);
    private static readonly PreservedInstance A = Item(1), B = Item(2);
    private static ResidualBatch One() => new([A.Instance], [], [A], [A.Instance]);
    private static Task Settle() => Task.CompletedTask;

    [Fact]
    public void OnlyExactPartitionAndSelectionAreAccepted()
    {
        Instance[] both = [A.Instance, B.Instance];
        Assert.Throws<InvalidOperationException>(() => new ResidualBatch(both, [], [A], [A.Instance]));
        Assert.Throws<InvalidOperationException>(() => new ResidualBatch(both, [B], [A], [B.Instance]));
        Assert.Throws<InvalidOperationException>(() => new ResidualBatch(both, [B], [A], []));
        Assert.Throws<InvalidOperationException>(() => new ResidualBatch(both, [], [A, B], [A.Instance, A.Instance]));
        Assert.Throws<InvalidOperationException>(() => new ResidualBatch(both, [A with { CreatedUtcTicks = 4 }], [A, B], [A.Instance]));
        foreach (var bad in new[] { A with { CreatedUtcTicks = 0 }, A with { Instance = A.Instance with { Role = Role.Main } },
            A with { Instance = A.Instance with { Pid = 2 } }, A with { Instance = A.Instance with { Path = B.Instance.Path } } })
            Assert.Throws<InvalidOperationException>(() => new ResidualBatch([bad.Instance, B.Instance], [], [bad, B], [B.Instance]));
    }

    [Fact]
    public async Task AllSelectionsAndNaturalDeparturesAcrossThreeTargets()
    {
        var all = new[] { A, B, Item(3) };
        for (int mask = 1; mask < 8; mask++)
        for (int gone = 0; gone < 8; gone++)
        {
            var approved = all.Where((_, i) => (mask & (1 << i)) != 0).Select(x => x.Instance).ToArray();
            var live = all.Where((_, i) => (gone & (1 << i)) == 0).ToHashSet();
            var batch = new ResidualBatch(all.Select(x => x.Instance).ToArray(), [], all, approved);
            Array.Fill(approved, Item(4).Instance);
            var requested = new List<int>();
            var r = await batch.RunAsync(() => [.. live], x => !live.Contains(x), _ => true, (x, step) =>
            {
                Assert.Equal(ResidualStep.RequestClose, step);
                Assert.True(live.Remove(x)); requested.Add(x.Instance.Pid);
                return Task.FromResult(true);
            }, Settle, default);
            var expected = Enumerable.Range(1, 3).Where(i => (mask & ~gone & (1 << (i - 1))) != 0).ToArray();
            Assert.Equal(expected, requested);
            Assert.Equal(new ResidualResult(expected.Length, expected.Length, 0, live.Count), r);
        }
    }

    [Fact]
    public async Task LateExitCountsOnlyOnReadbackAndNoAutomaticFallback()
    {
        foreach (bool delayed in new[] { false, true })
        {
            bool ended = false;
            var r = await One().RunAsync(() => ended ? [] : [A], _ => ended, _ => true, (_, step) =>
            {
                Assert.Equal(ResidualStep.RequestClose, step); return Task.FromResult(true);
            }, () => { ended = delayed; return Task.CompletedTask; }, default);
            Assert.Equal(delayed, r.Empty);
            Assert.Equal(delayed ? 1 : 0, r.Finished);
            Assert.Equal(1, r.Requested);
        }
    }

    [Fact]
    public async Task ChangedInventoryBeforeFallbackOrAtSettlementStopsWithoutRetry()
    {
        foreach (PreservedInstance[] next in new PreservedInstance[][] { [], [A, B], [A, A], [A with { CreatedUtcTicks = 9 }] })
        foreach (bool fallback in new[] { false, true })
        {
            int calls = 0;
            var batch = One();
            Task Run() => batch.RunAsync(() => calls == 0 ? [A] : next, _ => false, _ => true,
                (_, _) => Task.FromResult(++calls > 0), Settle, default, fallback);
            await Assert.ThrowsAsync<InvalidOperationException>(Run);
            await Assert.ThrowsAsync<InvalidOperationException>(Run);
            Assert.Equal(1, calls);
        }
    }

    [Fact]
    public async Task ReturnedExclusionAndLostOwnershipVetoNextRequest()
    {
        int checks = 0, calls = 0;
        var batch = new ResidualBatch([A.Instance, B.Instance], [B], [A], [A.Instance]);
        await Assert.ThrowsAsync<InvalidOperationException>(() => batch.RunAsync(() => ++checks <= 2 ? [A] : [A, B],
            _ => false, _ => true, (_, _) => Task.FromResult(++calls > 0), Settle, default, true));
        Assert.Equal(1, calls);
        await Assert.ThrowsAsync<InvalidOperationException>(() => One().RunAsync(() => [A], _ => false, _ => false,
            (_, _) => Task.FromResult(++calls > 0), Settle, default));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task ConcurrentReuseAndReopenDuringValidationNeverDispatch()
    {
        int calls = 0;
        bool reopened = false;
        var batch = One();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var leave = new ManualResetEventSlim();
        Task Run() => batch.RunAsync(() => reopened ? [A, B] : [A], _ => false,
            _ => { entered.SetResult(); leave.Wait(TimeSpan.FromSeconds(5)); reopened = true; return true; },
            (_, _) => Task.FromResult(++calls > 0), Settle, default);
        Task first = Task.Run(Run);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try { await Assert.ThrowsAsync<InvalidOperationException>(Run); }
        finally { leave.Set(); }
        await Assert.ThrowsAsync<InvalidOperationException>(() => first);
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task CancellationAtFinalValidationAndReuseNeverDispatch()
    {
        using var stop = new CancellationTokenSource();
        int calls = 0;
        var batch = One();
        Task Run() => batch.RunAsync(() => [A], _ => false, _ => { stop.Cancel(); return true; },
            (_, _) => Task.FromResult(++calls > 0), Settle, stop.Token, true);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(Run);
        await Assert.ThrowsAsync<InvalidOperationException>(Run);
        Assert.Equal(0, calls);
    }
}

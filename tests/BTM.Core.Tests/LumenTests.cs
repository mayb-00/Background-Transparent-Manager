using BTM.Core;
using Xunit;

namespace BTM.Core.Tests;

public class LumenTests
{
    private static readonly LumenFact A = new("工具", "2.1", LumenTopic.Startup, LumenSource.Dictionary, "开机启动", "未知实际值");
    private static readonly LumenFact B = A with { Version = "2.10", Finding = "随系统启动" };
    private static readonly LumenQuery Query = new("工具", "2.1", LumenTopic.Startup);

    private sealed class Ranker(Func<LumenPrompt, CancellationToken, Task<LumenSelection?>> call) : ILumenRanker
    {
        public Task<LumenSelection?> SelectAsync(LumenPrompt prompt, CancellationToken token) => call(prompt, token);
    }

    [Fact]
    public void ExactMatchOrResearchAdviceOnly()
    {
        var library = new LumenLibrary([B, A]);
        Assert.Equal(A, Assert.Single(library.Find(Query).Evidence));
        Assert.Equal(2, library.Find(Query with { Version = null }).Evidence.Count);
        foreach (var q in new[] { Query with { Name = "工具 Pro" }, Query with { Version = "2" }, Query with { Topic = LumenTopic.Background } })
        {
            var answer = library.Find(q);
            Assert.Empty(answer.Evidence);
            Assert.NotEmpty(answer.NextStep);
            Assert.False(answer.ActionAuthorized);
        }
    }

    [Fact]
    public async Task ReferencesStayInLocalEvidenceOnly()
    {
        var fact = A with { Source = LumenSource.Documentation, SourceReference = "Guide · 123" };
        var library = new LumenLibrary([fact]);
        var result = await library.SelectAsync(Query, new Ranker((p, _) =>
        {
            Assert.DoesNotContain("Guide", System.Text.Json.JsonSerializer.Serialize(p));
            return Task.FromResult<LumenSelection?>(new(p.Request, 0));
        }), default);
        Assert.Equal(fact.SourceReference, result!.SourceReference);
        foreach (string invalid in new[] { "", "x\ny", "a\u202eb", new string('a', 201) })
            Assert.Throws<InvalidDataException>(() => new LumenLibrary([A with { SourceReference = invalid }]));
    }

    [Fact]
    public void RejectInvalidData()
    {
        foreach (var bad in new[] { A with { Finding = "" }, A with { Limit = "\u202e变更" }, A with { Topic = (LumenTopic)99 } })
            Assert.Throws<InvalidDataException>(() => new LumenLibrary([bad]));
        Assert.Throws<InvalidDataException>(() => new LumenLibrary(Enumerable.Repeat(A, 257)));
    }

    [Fact]
    public async Task ScopedResponseCannotInventAnAnswer()
    {
        var library = new LumenLibrary([A, B]);
        Guid? first = null;
        var ranker = new Ranker((p, _) =>
        {
            Assert.Single(p.Options);
            first ??= p.Request;
            return Task.FromResult<LumenSelection?>(new(first.Value, 0));
        });
        Assert.Equal(A, await library.SelectAsync(Query, ranker, default));
        Assert.Null(await library.SelectAsync(Query, ranker, default));
        foreach (var index in new[] { -1, 1, int.MaxValue })
            Assert.Null(await library.SelectAsync(Query, new Ranker((p, _) => Task.FromResult<LumenSelection?>(new(p.Request, index))), default));
        Assert.Null(await library.SelectAsync(Query with { Name = "未知" }, new Ranker((_, _) => throw new Exception()), default));
    }

    [Fact]
    public async Task CancelWithoutWaitingForProvider()
    {
        using var source = new CancellationTokenSource();
        var pending = new TaskCompletionSource<LumenSelection?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var result = new LumenLibrary([A]).SelectAsync(Query, new Ranker((_, _) => pending.Task), source.Token);
        source.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => result.WaitAsync(TimeSpan.FromSeconds(3)));
        pending.SetResult(null);
    }
}

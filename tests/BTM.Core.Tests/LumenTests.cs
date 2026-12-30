using BTM.Core;
using Xunit;

namespace BTM.Core.Tests;

public class LumenTests
{
    private static readonly LumenFact A = new("工具", "2.1", LumenTopic.Startup, LumenSource.Dictionary, "开机启动", "未知实际值");
    private static readonly LumenFact B = A with { Version = "2.10", Finding = "随系统启动" };
    private static readonly LumenQuery Query = new("工具", "2.1", LumenTopic.Startup);

    [Fact]
    public void VersionMatchCannotCoverDifferentOrUnpinnedSiblings()
    {
        var pin = new StudyPin("Tool/App.exe", new string('a', 64), null, null);
        var f = A with { Version = "1.0.0.0", Pin = pin, Topic = LumenTopic.Settings,
            Source = LumenSource.Layout, SourceReference = "Dialog 23" };
        foreach (var invalid in new[] { f with { Pin = null }, f with { Pin = pin with { Image = new string('b', 64) } },
            f with { SourceReference = null }, f with { Version = "1" }, f with { Topic = LumenTopic.Background } })
            Assert.Throws<InvalidDataException>(() => new LumenLibrary([f, invalid]));
        var library = new LumenLibrary([f, f with { Version = "1.1.0.0", Pin = null }]);
        Assert.Equal(f, Assert.Single(library.FollowSetting(f).Evidence));
        Assert.Equal(2, library.SearchSettings("工具").Length);
    }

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
    public void SearchMatchesLiteralNameOrFindingOnlyWithinAllowedTopics()
    {
        var settings = A with { Name = "MyTool.*Pro", Topic = LumenTopic.Settings, SourceReference = "Guide" };
        var startup = A with { Finding = "Enable TOOL.* option" };
        var background = settings with { Topic = LumenTopic.Background };
        var library = new LumenLibrary([background, startup, settings]);

        Assert.Equal(new[] { settings, startup }, library.SearchSettings("tOoL.*"));
        Assert.Equal(settings, Assert.Single(library.SearchSettings("tool", LumenTopic.Settings)));
        Assert.Equal(startup, Assert.Single(library.SearchSettings("tool", LumenTopic.Startup)));
        Assert.Empty(library.SearchSettings("", LumenTopic.Background));
        Assert.Empty(library.SearchSettings("", (LumenTopic)99));
        foreach (var keyword in new[] { "^My", "2.1", "Guide", "未知", "Dictionary", "Startup" })
            Assert.Empty(library.SearchSettings(keyword));
        Assert.Equal(background, Assert.Single(library.Find(new(settings.Name, null, background.Topic)).Evidence));
    }

    [Fact]
    public void SearchOrdersByNameVersionAndTopicAndKeepsDistinctTiesInInputOrder()
    {
        var first = A with { Name = "alpha", Version = "9" };
        var startup = A with { Name = "Beta" };
        var settings = startup with { Topic = LumenTopic.Settings };
        var cited = settings with { SourceReference = "Guide" };
        var later = settings with { Version = "2.10" };
        var library = new LumenLibrary([later, startup, cited, first, settings, cited with { }]);

        Assert.Equal(new[] { first, cited, settings, startup, later }, library.SearchSettings("   "));
    }

    [Fact]
    public void SearchValidatesBeforeWhitespaceHandlingAndReturnsAllMatches()
    {
        string text = new('x', 81);
        var library = new LumenLibrary(Enumerable.Range(0, 256).Select(i => A with { Name = $"Tool{i}", Finding = text }));
        Assert.Equal(256, library.SearchSettings("").Length);
        Assert.Equal(256, library.SearchSettings(text[..80]).Length);
        foreach (var invalid in new[] { text, new string(' ', 81), "\t", "\r\n", "\u0085" })
            Assert.Empty(library.SearchSettings(invalid));
    }

    [Theory]
    [InlineData(LumenTopic.Settings, LumenTopic.Startup)]
    [InlineData(LumenTopic.Startup, LumenTopic.Settings)]
    public void FollowSettingPromotesOnlySelectedFactWithinExactScopeAndLeavesFindUnchanged(
        LumenTopic topic, LumenTopic otherTopic)
    {
        var selected = A with { Topic = topic, Source = LumenSource.Documentation, SourceReference = "Guide B" };
        var first = selected with { SourceReference = "Guide A" };
        var second = selected with { Finding = "选项位置" };
        var last = selected with { Source = LumenSource.Observation };
        var library = new LumenLibrary([
            first, selected with { Version = B.Version }, second, selected,
            selected with { Name = "工具 Pro" }, selected with { Topic = otherTopic },
            last, selected with { }, first with { }
        ]);
        var query = Query with { Topic = topic };
        var original = new[] { first, second, selected, last, selected, first };
        Assert.Equal(original, library.Find(query).Evidence);

        LumenAnswer answer = library.FollowSetting(selected);

        Assert.Equal(new[] { selected, first, second, last, first }, answer.Evidence);
        Assert.False(answer.ActionAuthorized);
        Assert.Equal(original, library.Find(query).Evidence);
    }

    [Fact]
    public void FollowSettingRejectsUnknownFactBackgroundAndNull()
    {
        var background = A with { Topic = LumenTopic.Background };
        var library = new LumenLibrary([A, background]);
        var outside = A with { SourceReference = "Unlisted guide" };

        Assert.ThrowsAny<ArgumentException>(() => library.FollowSetting(outside));
        Assert.ThrowsAny<ArgumentException>(() => library.FollowSetting(background));
        Assert.ThrowsAny<ArgumentException>(() => library.FollowSetting(null!));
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

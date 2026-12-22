using Xunit;

namespace BTM.Core.Tests;

public sealed class BehaviorBookTests
{
    private static StudyPoint At(int second, Role? role = null, long born = 1, bool complete = true, string? version = "1.0", int enabled = 0) =>
        new(DateTimeOffset.UnixEpoch.AddSeconds(second), role == null ? [] : [new(42, born, 0, role.Value, "fixture", 100, 0, true)], complete, enabled, version);

    [Fact]
    public void InitialAbsenceAndShortLivedHelpersAreNotOutcomes()
    {
        var book = new BehaviorBook();
        foreach (var p in new[] { At(0), At(5), At(10, Role.Main), At(15, Role.Background), At(20), At(24) }) book.Add(p);
        Assert.Equal(new BehaviorFacts(), book.Facts);
        book.Add(At(25)); book.Add(At(30));
        Assert.Equal(new BehaviorFacts(Empty: 1), book.Facts);
        book.Add(At(35, Role.Main));
        Assert.Equal(0, book.Facts.Returns);
    }

    [Fact]
    public void BackgroundNeedsStableIdentityAndCannotCountTwice()
    {
        var book = new BehaviorBook();
        foreach (var p in new[] { At(0, Role.Main), At(5, Role.Background), At(10, Role.Background, 2) }) book.Add(p);
        Assert.Equal(0, book.Facts.Background);
        book.Add(At(15, Role.Background, 2)); book.Add(At(20, Role.Background, 2));
        book.Add(At(25)); book.Add(At(30, Role.Background, 3, enabled: 1));
        Assert.Equal(new BehaviorFacts(Background: 1, Returns: 1, LoginChanges: 1), book.Facts);
        Assert.Contains("配置来源", book.Facts.Advice(false, false));
        Assert.Contains("共享", book.Facts.Advice(false, true));
        Assert.Contains("版本", book.Facts.Advice(true, true));
    }

    [Theory]
    [InlineData("gap")]
    [InlineData("incomplete")]
    [InlineData("tray")]
    [InlineData("unknown")]
    [InlineData("version")]
    public void BrokenEpisodesCannotInferNaturalExit(string reason)
    {
        var book = new BehaviorBook();
        book.Add(At(0, Role.Main));
        book.Add(reason switch
        {
            "incomplete" => At(5, complete: false),
            "tray" => At(5, Role.Tray),
            "unknown" => At(5, version: null),
            "version" => At(5, version: "2.0"),
            _ => At(21)
        });
        book.Add(At(25)); book.Add(At(30));
        Assert.Equal(0, book.Facts.Empty);
    }

    [Fact]
    public void NoCrossVersionHistoryAfterUnknownInterval()
    {
        var book = new BehaviorBook();
        foreach (var p in new[] { At(0, Role.Main), At(5), At(10), At(15, complete: false), At(20, version: "2.0") }) book.Add(p);
        Assert.Equal(new BehaviorFacts(), book.Facts);
        Assert.Throws<InvalidDataException>(() => book.Facts.Plus(new(Gaps: -1)));
        Assert.Equal(1000000, new BehaviorFacts(Empty: 999999).Plus(new(Empty: 55)).Empty);
    }

    [Fact]
    public void DemoAndAnalysisUseSameEpisodes()
    {
        var cards = StudyExample.Shelf();
        Assert.Equal(4, cards.Length);
        foreach (var c in cards) c.Validate();
        var books = cards.Select((_, i) => { var series = new StudySeries(); foreach (var p in StudyExample.Samples(i)) series.Add(p); return series.Behavior.Facts; }).ToArray();
        Assert.Equal(2, books[2].Background);
        Assert.Equal(3, books[3].Empty);
        Assert.Contains("无需主动干预", books[3].Advice(false, false));
    }

    [Fact]
    public void QuietModeIsScopedAndNotAnyOtherConsent()
    {
        var ordinary = new string('A', 64);
        var quiet = LaunchPreference.QuietScope(ordinary);
        Assert.NotNull(quiet);
        Assert.NotEqual(ordinary, quiet);
        Assert.NotEqual(LaunchPreference.QuietScope(new string('B', 64)), quiet);
        Assert.NotEqual(LaunchPreference.KeepScope(ordinary, 1, ["one"]), quiet);
        Assert.Null(LaunchPreference.QuietScope(null));
        Assert.Null(LaunchPreference.QuietScope(new string('-', 64)));
        Assert.NotEqual(ExitResponse.Confirmed, ExitResponse.Quiet);
    }
}

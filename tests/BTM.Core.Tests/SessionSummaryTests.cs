using Xunit;

namespace BTM.Core.Tests;

public sealed class SessionSummaryTests
{
    private const string App = "example-player";
    private const string Pair = "exit main=0 tray=0 deltaMs=202";
    private static string Log(params string[] events) => string.Concat(new[]
    {
        "session-request", "session-app " + App, "round-start 1", "main-start", "tray-observed"
    }.Concat(events).Select((e, i) => $"{DateTimeOffset.UnixEpoch.AddSeconds(i):o} {e}\n"));

    [Fact]
    public void OnlyReadsTheRegisteredApplicationAndDoesNotExposeUntrustedText()
    {
        string log = Log("paused PrivateExceptionText");
        Assert.Null(SessionSummary.Parse(log, "other"));
        Assert.Null(SessionSummary.Parse(log.Replace("session-app", "old-format"), App));
        Assert.Null(SessionSummary.Parse(Log("session-app " + App), App));
        Assert.Null(SessionSummary.Parse(Log(new string('a', 131072)), App));
        var summary = Assert.IsType<SessionSummary>(SessionSummary.Parse(log, App));
        Assert.Equal(SessionResult.Paused, summary.Result);
        Assert.DoesNotContain("PrivateExceptionText", summary.ToString());
    }

    [Theory]
    [InlineData("exit-feedback keep", SessionResult.Kept)]
    [InlineData("exit-preference keep", SessionResult.AutoKept)]
    [InlineData("exit-unconfirmed", SessionResult.Unconfirmed)]
    [InlineData("preserved-only remaining=2", SessionResult.Excluded)]
    [InlineData("exit-confirmed", SessionResult.Incomplete)]
    [InlineData("exit-prompt inventory-veto", SessionResult.Conflict)]
    [InlineData("observation-stop-request tray-menu", SessionResult.Stopped)]
    [InlineData("observation-stop-request session-lock", SessionResult.Interrupted)]
    [InlineData("verified cleaned=0 remaining=0", SessionResult.Verified)]
    [InlineData("verified cleaned=2 remaining=0", SessionResult.Incomplete)]
    [InlineData("verified cleaned=0 remaining=", SessionResult.Incomplete)]
    public void KeepsDecisionsSeparateFromOutcomes(string last, SessionResult expected)
    {
        var summary = SessionSummary.Parse(Log(Pair, last), App)!;
        Assert.Equal(expected, summary.Result);
    }

    [Fact]
    public void OnlyFinalReviewIndicatesCompletion()
    {
        const string result = "verified cleaned=2 remaining=0";
        var summary = SessionSummary.Parse(Log("lock-resume continued", Pair, "exit-confirmed", result), App)!;
        Assert.True(summary.Resumed);
        Assert.Equal(2, summary.Cleaned);
        Assert.Equal(0, summary.Remaining);
        Assert.Equal(SessionResult.Verified, summary.Result);
        foreach (string log in new[] { Log(Pair, "exit-confirmed", result, result), Log(Pair, "exit-confirmed", result)[..^1],
                 Log("exit main=broken", "exit-confirmed", result), Log(Pair, "exit-confirmed", "exit-prompt inventory-veto", result) })
        {
            var bad = SessionSummary.Parse(log, App)!;
            Assert.Equal(SessionResult.Incomplete, bad.Result);
            Assert.Null(bad.Remaining);
        }
    }

    [Fact]
    public void ShowsRememberedStartWithoutConfusingItWithAnExitDecision()
    {
        string log = Log(Pair, "preserved-only remaining=2");
        string stamp = $"{DateTimeOffset.UnixEpoch.AddSeconds(2):o} ";
        string Insert(string prefix) => log.Replace("round-start 1", prefix + "\n" + stamp + "round-start 1");
        string preview = "preserved-start excluded=2\n" + stamp;
        var kept = SessionSummary.Parse(Insert(preview + "launch-preference preserved"), App)!;
        Assert.Equal(RememberedLaunch.Preserved, kept.Preference);
        Assert.Equal(SessionResult.Excluded, kept.Result);
        Assert.Equal(SessionResult.Incomplete, SessionSummary.Parse(Insert("launch-preference preserved"), App)!.Result);
        Assert.Equal(SessionResult.Incomplete, SessionSummary.Parse(Insert(preview + "launch-preference ordinary"), App)!.Result);
        var ordinary = SessionSummary.Parse(Insert("launch-preference ordinary").Replace("preserved-only remaining=2", "exit-feedback keep"), App)!;
        Assert.Equal(RememberedLaunch.Ordinary, ordinary.Preference);
        Assert.Equal(SessionResult.Kept, ordinary.Result);
    }

    [Fact]
    public void ActionsAreCountsNotProofOfCompletion()
    {
        var log = Log(Pair, "exit-confirmed", "residual widget close-requested", "residual widget forced", "residual helper forced");
        var partial = SessionSummary.Parse(log, App)!;
        Assert.Equal(1, partial.CloseRequests);
        Assert.Equal(2, partial.ForceRequests);
        Assert.Equal(SessionResult.Incomplete, partial.Result);
        var stamp = $"{DateTimeOffset.UnixEpoch.AddMinutes(1):o} ";
        Assert.Equal(SessionResult.Interrupted, SessionSummary.Parse(log + stamp + "observation-stop-request session-lock\n", App)!.Result);
        Assert.Equal(SessionResult.Verified, SessionSummary.Parse(log + stamp + "verified cleaned=2 remaining=0\n", App)!.Result);
        foreach (var bad in new[] { "verified cleaned=0 remaining=0", "exit-feedback keep", "exit-unconfirmed" })
            Assert.Equal(SessionResult.Incomplete, SessionSummary.Parse(log + stamp + bad + "\n", App)!.Result);
        Assert.Equal(SessionResult.Remaining, SessionSummary.Parse(Log(Pair, "exit-prompt targets-gone", "exit-prompt remaining=1"), App)!.Result);
    }

    [Fact]
    public void ShowsScopedDeclarationAndDoesNotExposeUnknownEntryData()
    {
        var log = Log(Pair, "exit-declared one-shot", "exit-confirmed", "exit-subset count=1", "residual widget forced", "verified cleaned=1 remaining=1");
        string stamp = $"{DateTimeOffset.UnixEpoch.AddSeconds(2):o} ";
        var result = SessionSummary.Parse(log.Replace("round-start 1", "launch-origin desktop\n" + stamp + "round-start 1"), App)!;
        Assert.True(result.Declared);
        Assert.Equal(1, result.Subset);
        Assert.Equal("个人桌面", result.Origin);
        Assert.Equal(SessionResult.Remaining, result.Result);
        Assert.DoesNotContain("secret", SessionSummary.Parse(log.Replace("round-start 1", "launch-origin secret\n" + stamp + "round-start 1"), App)!.ToString());
    }

    [Fact]
    public void DistinguishesTimeoutAndSuccessfulContinuation()
    {
        Assert.Equal(SessionResult.TimedOut, SessionSummary.Parse(Log("lock-resume timeout", "observation-stop-request session-lock"), App)!.Result);
        var session = SessionSummary.Parse(Log(Pair, "continuous-reopen revoked-previous-prompt", "round-start 2",
            "main-start", "tray-observed", Pair, "exit-confirmed", "verified cleaned=1 remaining=1"), App)!;
        Assert.Equal(2, session.Rounds);
        Assert.Equal(SessionResult.Remaining, session.Result);
        Assert.Equal(1, session.Remaining);
    }
}

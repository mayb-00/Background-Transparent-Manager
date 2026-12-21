using BTM.Core;
using Xunit;

namespace BTM.Core.Tests;

public sealed class LaunchPreferenceTests
{
    private static readonly Guid Build = Guid.NewGuid();
    private static readonly DateTimeOffset Managed = DateTimeOffset.UnixEpoch.AddYears(50);

    private static string? Scope(string? id = "example", string installation = "test-user.installation", string version = "1.0",
        Guid? build = null, DateTimeOffset? started = null, bool host = true, bool queued = false,
        bool reopening = false, int release = 0, int keep = 0) =>
        LaunchPreference.Scope(id, installation, version, build ?? Build, started ?? Managed, host, queued, reopening, release, keep);

    [Fact, Trait("Case", "OPEN-01")]
    public void OnlyExactRememberedScopeCanSkipAnOrdinaryPrompt()
    {
        var saved = Scope();
        Assert.True(LaunchPreference.Matches(Scope(), saved));
        Assert.False(LaunchPreference.Matches(null, null));
        Assert.False(LaunchPreference.Matches(saved, null));
        Assert.False(LaunchPreference.Matches(saved, saved + " "));
        Assert.False(LaunchPreference.Matches(Scope(id: "other"), saved));
        Assert.False(LaunchPreference.Matches(Scope(installation: "another-user.installation"), saved));
        Assert.False(LaunchPreference.Matches(Scope(version: "1.1"), saved));
        Assert.False(LaunchPreference.Matches(Scope(build: Guid.NewGuid()), saved));
        Assert.False(LaunchPreference.Matches(Scope(started: Managed.AddTicks(1)), saved));
        Assert.True(LaunchPreference.Matches(Scope(started: Managed.ToOffset(TimeSpan.FromHours(8))), saved));
    }

    [Fact, Trait("Case", "OPEN-02"), Trait("Case", "REOPEN-01"), Trait("Case", "REOPEN-02")]
    public void ScopeIsUnavailableForNonOrdinaryLaunchesEvenWithAnExistingPreference()
    {
        Assert.Null(Scope(id: null));
        Assert.Null(Scope(id: "../test"));
        Assert.Null(Scope(build: Guid.Empty));
        Assert.Null(Scope(host: false));
        Assert.Null(Scope(queued: true));
        Assert.Null(Scope(reopening: true));
        Assert.Null(Scope(keep: 1));
        Assert.Null(Scope(release: 1));
        Assert.Null(LaunchPreference.Scope("example", "key", "1.0", Build, null, true, false, false, 0, 0));
    }
}

using BTM.Core;
using Xunit;

namespace BTM.Core.Tests;

public sealed class LaunchPreferenceTests
{
    [Fact]
    public void CheckboxesFollowFilesNotPositionsAndCannotActAsAutomaticKeep()
    {
        string[] paths = ["one.exe", "two.exe"];
        var scope = LaunchPreference.KeepScope(new string('A', 64), 1, paths);
        var digest = LaunchPreference.Selection(scope, paths, 1);
        Assert.NotNull(digest);
        Assert.False(LaunchPreference.Matches(scope, digest));
        Assert.Equal(digest, LaunchPreference.Selection(scope, ["two.exe", "one.exe"], 2));
        Assert.NotEqual(digest, LaunchPreference.Selection(scope, paths, 2));
        Assert.NotEqual(digest, LaunchPreference.Selection(new string('B', 64), paths, 1));
        Assert.Null(LaunchPreference.Selection(scope, paths, 0));
        Assert.Null(LaunchPreference.Selection(scope, paths, 4));
        Assert.Null(LaunchPreference.Selection(scope, ["a", "A"], 1));
        Assert.Null(LaunchPreference.Selection(null, paths, 1));
    }

    [Fact, Trait("Case", "EXIT-06")]
    public void KeepIsBoundToExactSetAndCannotMatchLaunchOrAnotherRound()
    {
        var scope = new string('A', 64);
        var saved = LaunchPreference.KeepScope(scope, 1, ["b.exe", "a.exe"]);
        Assert.NotNull(saved);
        Assert.False(LaunchPreference.Matches(scope, saved));
        Assert.Equal(saved, LaunchPreference.KeepScope(scope, 1, ["a.exe", "b.exe"]));
        Assert.NotEqual(saved, LaunchPreference.KeepScope(scope, 1, ["a.exe"]));
        Assert.NotEqual(saved, LaunchPreference.KeepScope(new string('B', 64), 1, ["a.exe", "b.exe"]));
        Assert.Null(LaunchPreference.KeepScope(scope, 2, ["a.exe", "b.exe"]));
        Assert.Null(LaunchPreference.KeepScope(null, 1, ["a.exe"]));
        Assert.Null(LaunchPreference.KeepScope(scope, 1, []));
        Assert.Null(LaunchPreference.KeepScope(scope, 1, ["a.exe", "A.exe"]));
    }

    [Fact, Trait("Case", "EXIT-06")]
    public void OnlyCompleteOrdinaryBackgroundSetsCanSkipWithKeep()
    {
        var a = new Instance(3, "a.exe", Role.Background, "A", "a.exe");
        var b = a with { Pid = 4, File = "b.exe", Path = "b.exe" };
        var main = a with { Role = Role.Main };
        Assert.True(LaunchPreference.MayRememberKeep(1, 0, 0, 0, [a,b], [b,a]));
        Assert.False(LaunchPreference.MayRememberKeep(2, 0, 0, 0, [a], [a]));
        Assert.False(LaunchPreference.MayRememberKeep(1, 1, 0, 0, [a], [a]));
        Assert.False(LaunchPreference.MayRememberKeep(1, 0, 1, 0, [a], [a]));
        Assert.False(LaunchPreference.MayRememberKeep(1, 0, 0, 1, [a], [a]));
        Assert.False(LaunchPreference.MayRememberKeep(1, 0, 0, 0, [a,b], [a]));
        Assert.False(LaunchPreference.MayRememberKeep(1, 0, 0, 0, [a], [b]));
        Assert.False(LaunchPreference.MayRememberKeep(1, 0, 0, 0, [a,a], [a,a]));
        Assert.False(LaunchPreference.MayRememberKeep(1, 0, 0, 0, [main], [main]));
        Assert.False(LaunchPreference.MayRememberKeep(1, 0, 0, 0, [], []));
    }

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

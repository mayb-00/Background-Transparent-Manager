using BTM.Core;
using Xunit;

namespace BTM.Core.Tests;

[Trait("Case", "OPEN-02")]
public sealed class PreservedPreferenceTests
{
    private static readonly Guid Build = Guid.NewGuid();
    private static readonly DateTimeOffset Managed = DateTimeOffset.UnixEpoch;
    private static readonly PreservedInstance A = new(new(17, "a.exe", Role.Background, "a", "a.exe"), Managed.UtcTicks + 1);
    private static readonly PreservedInstance B = new(new(18, "b.exe", Role.Background, "b", "b.exe"), Managed.UtcTicks + 2);
    private static readonly SessionRule Rules = new("app.json", "stage.exe", [], [new("a.exe", "a"), new("b.exe", "b")], AllowPreservedStart: true);

    private static string? Scope(PreservedInstance[] items, SessionRule? rules = null, bool queued = false,
        bool reopening = false, int release = 0, bool host = true, Guid? build = null, DateTimeOffset? started = null) =>
        LaunchPreference.PreservedScope("example", "local", "1.0", build ?? Build, started ?? Managed,
            host, queued, reopening, release, rules ?? Rules, items);

    [Fact]
    public void MatchesOnlyTheSameInstancesAndNeverTheOtherPreferences()
    {
        var saved = Scope([A, B]);
        Assert.NotNull(saved);
        Assert.Equal(saved, Scope([B, A]));
        var ordinary = LaunchPreference.Scope("example", "local", "1.0", Build, Managed, true, false, false, 0, 0);
        Assert.NotEqual(ordinary, saved);
        Assert.NotEqual(LaunchPreference.KeepScope(ordinary, 1, ["a.exe", "b.exe"]), saved);
        Assert.NotEqual(saved, Scope([A, B with { CreatedUtcTicks = B.CreatedUtcTicks + 1 }]));
        Assert.NotEqual(saved, Scope([A, B with { Instance = B.Instance with { Pid = 20 } }]));
        Assert.NotEqual(saved, Scope([A, B with { Instance = B.Instance with { Path = "another/b.exe" } }]));
        Assert.NotEqual(saved, Scope([A, B], build: Guid.NewGuid()));
        Assert.NotEqual(saved, Scope([A, B], started: Managed.AddTicks(-1)));
    }

    [Fact]
    public void ExcludesPartialAndAmbiguousPreviews()
    {
        Assert.Null(Scope([]));
        Assert.Null(Scope([A]));
        Assert.Null(Scope([A, A]));
        Assert.Null(Scope([A, B with { CreatedUtcTicks = Managed.UtcTicks }]));
        Assert.Null(Scope([A, B with { Instance = B.Instance with { Role = Role.Main } }]));
        Assert.Null(Scope([A, B with { Instance = B.Instance with { Path = "A.exe" } }]));
    }

    [Fact]
    public void NeverAvailableForDiagnosticsOrIntervention()
    {
        Assert.Null(Scope([A, B], Rules with { ObserveLockPair = true }));
        Assert.Null(Scope([A, B], Rules with { AllowLockResume = true, ExtendedLockWait = true }));
        Assert.Null(Scope([A, B], Rules with { AllowPreservedStart = false }));
        Assert.Null(Scope([A, B], queued: true));
        Assert.Null(Scope([A, B], reopening: true));
        Assert.Null(Scope([A, B], release: 1));
        Assert.Null(Scope([A, B], host: false));
    }
}

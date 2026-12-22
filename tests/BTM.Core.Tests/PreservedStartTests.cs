using System.Text.Json;
using Xunit;

namespace BTM.Core.Tests;

[Trait("Case", "REOPEN-01")]
[Trait("Case", "STOP-01")]
public sealed class PreservedStartTests
{
    private const string Path = @"C:\Example\widget.exe";
    private static readonly Instance Widget = new(11, "widget.exe", Role.Background, "widget", Path);
    private static readonly Instance Helper = new(12, "helper.exe", Role.Background, "helper", @"C:\Example\helper.exe");
    private static readonly Residual Rule = new("widget.exe", "--tray", "--prior");
    private static readonly PreservedInstance[] Both = [new(Widget, 120), new(Helper, 130)];

    [Fact]
    public void StaggeredArrivalAllowsOnlyMonotoneVerifiedSets()
    {
        Assert.True(PreservedStart.ExtendsBaseline([], [], 2));
        Assert.True(PreservedStart.ExtendsBaseline([], [Both[0]], 2));
        Assert.True(PreservedStart.ExtendsBaseline([Both[0]], [Both[1], Both[0]], 2));
        Assert.False(PreservedStart.ExtendsBaseline([Both[0]], [Both[1]], 2));
        Assert.False(PreservedStart.ExtendsBaseline([Both[0]], [new(Widget, 121), Both[1]], 2));
        Assert.False(PreservedStart.ExtendsBaseline([], [Both[0], Both[0]], 2));
        Assert.False(PreservedStart.ExtendsBaseline([], Both, 1));
        Assert.False(PreservedStart.ExtendsBaseline([], [], 0));
    }

    [Fact]
    public void LegacySessionProfilesDoNotOptInAndQueuedRequestsMustStillStartClean()
    {
        const string json = """
            {"config":"config.json","staged":"stage.exe","updaters":[],
             "residuals":[{"file":"widget.exe","argument":"--tray"}]}
            """;
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { RespectRequiredConstructorParameters = true };
        var rules = JsonSerializer.Deserialize<SessionRule>(json, options)!;
        Assert.False(PreservedStart.CanInspect(rules, [Widget], queued: false));
        var enabled = rules with { AllowPreservedStart = true };
        Assert.True(PreservedStart.CanInspect(enabled, [Widget], queued: false));
        Assert.False(PreservedStart.CanInspect(enabled, [Widget], queued: true));
        Assert.False(PreservedStart.CanInspect(enabled, [Widget, Helper], queued: false));
        Assert.False(PreservedStart.CanInspect(enabled, [Widget with { Role = Role.Main }], queued: false));
        Assert.False(PreservedStart.CanInspect(enabled, [Widget with { Role = Role.Tray }], queued: false));
    }

    [Theory]
    [InlineData("--tray", true, 2, 120, true)]
    [InlineData("--prior", true, 2, 120, false)]
    [InlineData("--task", true, 2, 120, false)]
    [InlineData("--tray --other", true, 2, 120, false)]
    [InlineData("--tray", false, 2, 120, false)]
    [InlineData("--tray", true, 3, 120, false)]
    [InlineData("--tray", true, 2, 99, false)]
    [InlineData("--tray", true, 2, 100, false)]
    [InlineData("--tray", true, 2, 201, false)]
    public void OnlyTheCurrentUsersKnownBackgroundRoleAfterManagementCanStay(
        string argument, bool user, int session, long created, bool expected)
    {
        Assert.Equal(expected, PreservedStart.MayKeep(Widget, Rule, Path, $"\"{Path}\" {argument}", user, session, 2, created, 100, 200));
    }

    [Fact]
    public void MatchingArgumentsAloneCannotValidateAWrongPathOrRole()
    {
        bool Check(Instance p) => PreservedStart.MayKeep(p, Rule, Path, Path + " --tray", true, 2, 2, 120, 100, 200);
        Assert.False(Check(Widget with { Path = @"C:\Other\widget.exe" }));
        Assert.False(Check(Widget with { Role = Role.Tray }));
        Assert.False(Check(Widget with { Role = Role.Main }));
        Assert.False(Check(Widget with { Pid = 0 }));
    }

    [Fact]
    public void RecheckAllowsNaturalExitButNotNewOrReplacedBackgroundInstances()
    {
        Assert.True(PreservedStart.MatchesPreview(Both, [Both[1], Both[0]]));
        Assert.True(PreservedStart.MatchesPreview(Both, [Both[0]]));
        Assert.True(PreservedStart.MatchesPreview(Both, []));
        Assert.False(PreservedStart.MatchesPreview(Both, [new(Widget, 121)]));
        Assert.False(PreservedStart.MatchesPreview(Both, [new(Widget with { Pid = 13 }, 120)]));
        Assert.False(PreservedStart.MatchesPreview([Both[0]], Both));
        Assert.False(PreservedStart.MatchesPreview(Both, [Both[0], Both[0]]));
        Assert.False(PreservedStart.MatchesPreview([Both[0], new(Widget with { Pid = 13 }, 130)], []));
        Assert.False(PreservedStart.MatchesPreview([], []));
    }

    [Fact]
    [Trait("Case", "EXIT-06")]
    public void ExclusionIsConservativeAndNeverTurnsIntoOwnership()
    {
        Assert.True(PreservedStart.Excludes(Both, Widget));
        Assert.True(PreservedStart.Excludes(Both, Helper with { Path = @"C:\Other\app.exe" }));
        var fresh = Widget with { Pid = 13 };
        Assert.False(PreservedStart.Excludes(Both, fresh));
        Assert.False(SessionPolicy.Owned(Path, Rule, Path + " --tray", true, 2, 2, 120, 210, 300));
        Assert.False(SessionPolicy.Owned(Path, Rule, Path + " --tray", false, 2, 2, 240, 210, 300));
    }
}

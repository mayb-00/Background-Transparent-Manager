using BTM.Core;
using Xunit;

namespace BTM.Tests;
public class SessionTests
{
    private const string Current = "{\"app_name\":\"example\",\"cur_path\":\"1.2.3\"}";
    [Fact, Trait("Case", "OPEN-01")]
    public void RoutineDuplicateIsStillBlockedAndNeverMasksAnUncertainSnapshot()
    {
        var main = new Instance(1, "main.exe", Role.Main, "main", "main.exe");
        var tray = new Instance(2, "tray.exe", Role.Tray, "tray", "tray.exe");
        var app = new AppSnapshot(DateTimeOffset.UtcNow, "example", new(Installation.Verified, "root", "1.0", ""),
            true, [], [main, tray], []);
        Assert.True(SessionPolicy.DuplicateCandidate(app));
        Assert.NotNull(SessionPolicy.Block(app, true));
        Assert.False(SessionPolicy.DuplicateCandidate(app with { Processes = [main] }));
        Assert.False(SessionPolicy.DuplicateCandidate(app with { Processes = [tray] }));
        Assert.False(SessionPolicy.DuplicateCandidate(app with { Processes = [main, tray, tray with { Pid = 3 }] }));
        Assert.False(SessionPolicy.DuplicateCandidate(app with { Processes = [main, tray with { Pid = 1 }] }));
        Assert.False(SessionPolicy.DuplicateCandidate(app with { Tested = false }));
        Assert.False(SessionPolicy.DuplicateCandidate(app with { Example = true }));
        Assert.False(SessionPolicy.DuplicateCandidate(app with { Warnings = ["update"] }));
        Assert.False(SessionPolicy.DuplicateCandidate(app with { Install = app.Install with { State = Installation.Uncertain } }));
        var entry = new Entry("service", "sample", "sample", Startup.Manual, "", true);
        Assert.False(SessionPolicy.DuplicateCandidate(app with { Entries = [entry] }));
        Assert.False(SessionPolicy.DuplicateCandidate(app with { Entries = [entry with { Running = false, Status = Startup.Enabled }] }));
        Assert.False(SessionPolicy.DuplicateCandidate(app with { Entries = [entry with { Running = false, Status = Startup.Unknown }] }));
    }

    [Fact, Trait("Case", "OPEN-01"), Trait("Case", "STOP-01")]
    public void ActiveRolesBlockAnUnobservedRelaunchEvenWithPreservableBackground()
    {
        Instance[] background = [new(21, "widget.exe", Role.Background, "widget", "widget.exe"),
            new(22, "helper.exe", Role.Background, "helper", "helper.exe")];
        var idle = new AppSnapshot(DateTimeOffset.UtcNow, "example", new(Installation.Verified, "root", "1.0", ""),
            true, [], background, []);
        var mains = Enumerable.Range(1, 9).Select(pid => new Instance(pid, "app.exe", Role.Main, "main", "app.exe"));
        var tray = new Instance(10, "tray.exe", Role.Tray, "tray", "tray.exe");
        Assert.Null(SessionPolicy.Block(idle, true));
        foreach (Instance[] active in new Instance[][] { [.. mains, tray], [tray], [.. mains] })
        {
            var mixed = idle with { Processes = [.. background, .. active] };
            Assert.NotNull(Policy.Block(mixed));
            Assert.NotNull(SessionPolicy.Block(mixed, true));
            Assert.False(SessionPolicy.StillPending(background, mixed.Processes));
        }
    }

    [Fact]
    [Trait("Case", "EXIT-05")]
    public void UpdateMarkersOverrideAnUnchangedVersion()
    {
        Assert.Null(SessionPolicy.UpdateReason(Current, "example", "1.2.3", false, false));
        Assert.NotNull(SessionPolicy.UpdateReason(Current, "example", "1.2.3", true, false));
        Assert.NotNull(SessionPolicy.UpdateReason(Current, "example", "1.2.3", false, true));
        Assert.NotNull(SessionPolicy.UpdateReason(Current, "example", "1.2.4", false, false));
        var pending = Current[..^1] + ",\"new_path\":\"1.2.4\",\"need_update\":true}";
        Assert.Contains("1.2.4", SessionPolicy.UpdateReason(pending, "example", "1.2.3", false, false));
    }
    [Theory]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("incomplete")]
    [InlineData("{\"app_name\":\"example\",\"cur_path\":\"1.2.3\",\"need_update\":1}")]
    public void UnknownUpdateStateBlocks(string data) =>
        Assert.Equal(SessionPolicy.Unknown, SessionPolicy.UpdateReason(data, "example", "1.2.3", false, false));
    [Theory]
    [InlineData(0, 0, 2, true)]
    [InlineData(null, 0, 1, false)]
    [InlineData(0, null, 1, false)]
    [InlineData(1, 0, 1, false)]
    [InlineData(0, -1, 2, false)]
    [InlineData(0, 0, -30, false)]
    [InlineData(0, 0, -15, true)]
    [InlineData(0, 0, 15, true)]
    [InlineData(0, 0, 16, false)]
    [Trait("Case", "EXIT-02")]
    public void WithoutSpecialRuleOnlyPairedZeroCodesAllowPrompt(int? main, int? tray, int seconds, bool ok) =>
        Assert.Equal(ok, SessionPolicy.MayAsk(null, main, tray, TimeSpan.FromSeconds(seconds)));
    [Theory]
    [InlineData(1, 1, 0, 759, true)]
    [InlineData(1, 1, 0, 3439, true)]
    [InlineData(null, 1, 0, 759, false)]
    [InlineData(1, 1, 0, -759, false)]
    [InlineData(1, 1, 0, 0, false)]
    [InlineData(1, 1, 0, 5000, true)]
    [InlineData(1, 1, 0, 5001, false)]
    [InlineData(1, 1, 1, 759, false)]
    [InlineData(1, 2, 0, 759, false)]
    [InlineData(-1, -1, 0, 759, false)]
    [Trait("Case", "EXIT-02")]
    public void TrayFirstPatternOnlyPermitsPrompt(int? configured, int main, int tray, int ms, bool expected)
    {
        var delta = TimeSpan.FromMilliseconds(ms);
        Assert.Equal(expected, SessionPolicy.MayAsk(configured, main, tray, delta));
    }

    [Theory]
    [Trait("Case", "EXIT-04")]
    [InlineData(null, 0)]
    [InlineData(0, null)]
    [InlineData(1, null)]
    [InlineData(null, null)]
    public void AConfiguredExitCodeCannotReplaceAMissingProcessExit(int? main, int? tray) =>
        Assert.False(SessionPolicy.MayAsk(1, main, tray, TimeSpan.FromMilliseconds(200)));

    [Fact]
    [Trait("Case", "EXIT-02")]
    public void PairedZeroBoundaryIsInclusiveInBothOrders()
    {
        foreach (int order in new[] { -1, 1 })
        {
            var limit = TimeSpan.FromSeconds(15 * order);
            Assert.True(SessionPolicy.MayAsk(null, 0, 0, limit));
            Assert.False(SessionPolicy.MayAsk(null, 0, 0, limit + TimeSpan.FromTicks(order)));
        }
    }

    [Fact]
    [Trait("Case", "EXIT-03")]
    public void NothingToCleanDoesNotRequireAnIntentDecision()
    {
        Assert.Equal(ExitReview.NoResiduals, SessionPolicy.ReviewExit([], [], null, 0, 0, TimeSpan.Zero));
        Assert.Equal(ExitReview.NoResiduals, SessionPolicy.ReviewExit([], [], null, 1, 2, TimeSpan.FromSeconds(1)));
    }

    [Fact]
    [Trait("Case", "EXIT-06")]
    [Trait("Case", "REOPEN-01")]
    public void ReusedBackgroundIsNotAZeroResultOrAReasonToAsk()
    {
        var pet = new Instance(1, "pet.exe", Role.Background, "pet", @"C:\App\pet.exe");
        var guard = new Instance(2, "guard.exe", Role.Background, "guard", @"C:\App\guard.exe");
        PreservedInstance[] kept = [new(pet, 100)];
        ExitReview Review(params Instance[] current) => SessionPolicy.ReviewExit(current, kept, null, 0, 0, TimeSpan.Zero);
        Assert.Equal(ExitReview.PreservedOnly, Review(pet));
        Assert.Equal(ExitReview.CheckOwnership, Review(pet, guard));
        Assert.Equal(ExitReview.UnexpectedRole, Review(pet with { Role = Role.Main }));
        Assert.Equal(ExitReview.UnexpectedRole, Review(pet, guard with { Role = Role.Tray }));
        Assert.Equal(ExitReview.IncompleteSignal, SessionPolicy.ReviewExit([pet, guard], kept, null, 0, null, TimeSpan.Zero));
    }

    [Fact]
    [Trait("Case", "REOPEN-04")]
    public void ReopeningOrNewBackgroundInstanceInvalidatesConsent()
    {
        var pet = new Instance(1, "pet.exe", Role.Background, "pet", @"C:\App\pet.exe");
        var guard = new Instance(2, "guard.exe", Role.Background, "guard", @"C:\App\guard.exe");
        bool Pending(params Instance[] current) => SessionPolicy.StillPending([pet, guard], current);
        Assert.True(Pending(guard, pet));
        Assert.True(Pending(guard));
        Assert.False(Pending(pet, guard with { Pid = 3 }));
        Assert.False(Pending(pet, guard, pet with { Role = Role.Main, Pid = 4 }));
        Assert.False(Pending(pet with { Role = Role.Tray }));
        Assert.False(SessionPolicy.StillPending([], [pet]));
    }

    [Fact]
    [Trait("Case", "OPEN-02")]
    public void ExistingTaskHelperRequiresSeparateConsentAndUnchangedInstance()
    {
        const string path = @"C:\Example\helper.exe";
        const string args = "--task";
        var p = new Instance(20, "helper.exe", Role.Background, "helper", path);
        bool Eligible(Instance[] current, Instance? approved, string parameters = args, bool owner = true, int session = 2, long created = 40) =>
            SessionPolicy.ExistingHelper(current, approved, path, args, $"\"{path}\" {parameters}", owner, session, 2, created, 50);
        Assert.True(Eligible([p], p));
        Assert.False(Eligible([p], null));
        Assert.False(Eligible([p with { Pid = 21 }], p));
        Assert.False(Eligible([p, p with { Pid = 22 }], p));
        Assert.False(Eligible([p], p, "--manual"));
        Assert.False(Eligible([p], p, owner: false));
        Assert.False(Eligible([p], p, session: 3));
        Assert.False(Eligible([p], p, created: 50));
        Assert.False(Eligible([p], p, created: 51));
        var other = p with { Role = Role.Main };
        Assert.False(Eligible([other], other));
    }
    [Fact]
    public void ExistingWindowAndTaskRequireAnUnchangedPair()
    {
        var a = new Instance(2, "a.exe", Role.Background, "a", @"C:\App\a.exe");
        var b = new Instance(3, "b.exe", Role.Background, "b", @"C:\App\b.exe");
        bool Match(Instance[] current) => SessionPolicy.PriorSet(current, [a,b], a.Path, b.Path);
        Assert.True(Match([b,a]));
        Assert.False(Match([a]));
        Assert.False(Match([a,b with { Pid = 4 }]));
        Assert.False(Match([a,b,a]));
        Assert.False(SessionPolicy.PriorSet([a,b], [a,b], a.Path, null));
        Assert.False(SessionPolicy.PriorSet([b,b], [b,b], a.Path, b.Path));
        Assert.False(SessionPolicy.PriorSet([b], [b], a.Path, null));
    }

    [Fact]
    public void OnlyExactAlternateSourceIsAcceptedForNewWindow()
    {
        const string path = @"C:\App\b.exe";
        var rule = new Residual("b.exe", "--tray", "--app");
        Assert.True(rule.Matches(path + " --tray", path));
        Assert.True(rule.Matches(path + " --app", path));
        Assert.False(rule.Matches(path + " --app --other", path));
        Assert.False(rule.Matches(path + " --other", path));
        Assert.False(SessionPolicy.PriorIdentity("--app", path, path + " --tray", true, 2, 2, 10, 11));
        Assert.False(SessionPolicy.Owned(path, rule, path + " --app", true, 2, 2, 10, 11, 12));
    }

    [Fact]
    public void OnlyCurrentSessionAndExactBackgroundRole()
    {
        const string path = @"C:\Apps\Example\widget.exe";
        bool Test(string args = "--pet", int session = 2, bool user = true, int created = 10) =>
            SessionPolicy.Owned(path, new Residual("pet.exe", "--pet"), $"\"{path}\" {args}", user, session, 2, created, 5, 20);
        Assert.True(Test());
        Assert.False(Test("--renderer"));Assert.False(Test("--pet --other"));
        Assert.False(Test(session:3));Assert.False(Test(user:false));
        Assert.False(Test(created:4));Assert.False(Test(created:21));
    }
}

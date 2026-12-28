using BTM.Core;
using Xunit;

public class StudyHintsTests
{
    private const string Path = @"D:\Paper\App.exe";
    [Fact]
    public void SharedNameNeverVerifiesAPath()
    {
        var profile = new OfflineProfile("paper", "Paper", "Paper", "1", "1", "guide", "", "",
            [new("App.exe", "signed", "hash")], "a", "b", "1");
        var index = new CatalogHints([profile, profile with { Id = "water", Folder = @"Suite\Water" }]);
        index.Add(null, "APP.EXE");
        index.Add(@"D:\PAPER\app.Exe", null);
        index.Add(@"D:\Paper2\App.exe", null);
        index.Add(@"D:\Suite\Water\other.exe", null);
        index.Add(@"D:\Paper\..\App.exe", "app.exe");
        Assert.Equal(new CatalogHint("paper", 1, 0, 2), index["paper"]);
        Assert.Equal(new CatalogHint("water", 0, 1, 2), index["water"]);
        Assert.False(index["paper"].ActionAuthorized);
    }

    [Fact]
    public void RunCommandIsEvidenceOnly()
    {
        LoginEvidence Inspect(string line, bool overlay = false) => LoginEvidence.Inspect([Path], [(line, overlay)]);
        Assert.Equal(LoginSignal.Direct, Inspect($"\"{Path}\"").Signal);
        Assert.Equal(LoginSignal.WithArguments, Inspect(Path + " /autorun").Signal);
        Assert.Equal(LoginSignal.PreferenceOverlay, Inspect(Path, true).Signal);
        Assert.Equal(LoginSignal.Multiple, LoginEvidence.Inspect([Path], [(Path, false), (Path, true)]).Signal);
        Assert.False(Inspect(Path).ActionAuthorized);
        foreach (var line in new[] { "cmd /c " + Path, Path + ".old", $"\"{Path}\"/x", $"\"{Path}", "%dir%\\App.exe" })
            Assert.Equal(LoginSignal.NotMatched, Inspect(line).Signal);
    }

    [Fact]
    public void RecoveryNeedsBothSignalsAndExactRegistration()
    {
        var before = new PreferenceSample(new('A', 64), new('B', 64), true, false, 0, true);
        var changed = before with { Enabled = false, Registration = null, Ms = 1 };
        var confirmed = changed with { Ms = 5001 };
        var restored = before with { Ms = 5002 };
        var final = before with { Ms = 10002 };
        Assert.Equal(PreferenceResult.Restricted, PreferenceTrial.Review(before, changed, confirmed));
        Assert.Equal(PreferenceResult.Restored, PreferenceTrial.Review(before, changed, confirmed, restored, final));
        Assert.Equal(PreferenceResult.Unconfirmed, PreferenceTrial.Review(before, changed, confirmed with { Complete = false }));
        Assert.Equal(PreferenceResult.Conflict, PreferenceTrial.Review(before, changed, confirmed with { Overlay = true }));
        Assert.Equal(PreferenceResult.Conflict, PreferenceTrial.Review(before, changed, confirmed with { Registration = before.Registration }));
        Assert.Equal(PreferenceResult.Unconfirmed, PreferenceTrial.Review(before, changed, confirmed, restored, final with { Ms = 10001 }));
        Assert.Equal(PreferenceResult.Conflict, PreferenceTrial.Review(before, changed, confirmed, restored, final with { Identity = new string('C', 64) }));
        Assert.Equal(PreferenceResult.Conflict, PreferenceTrial.Review(before, changed, confirmed, restored, final with { Registration = new string('D', 64) }));
    }

    [Theory]
    [InlineData("退出登录")]
    [InlineData("退出账号")]
    [InlineData("退出会议")]
    [InlineData("退出账户")]
    public void NeverProposeLogout(string label) => Assert.Null(SurfaceStudy.Recognize(label, label[2..]));

    [Fact]
    public void PublicMenuLabelsNeedConsistentEvidence()
    {
        var item = new PublicControl("退出", SurfaceRole.Label, 1, true, null);
        var settings = item with { Label = "设置" };
        SurfaceAdvice Hint(params PublicControl[] controls) => SurfaceStudy.Suggest(SurfaceIntent.Exit, "纸船", controls, true, true);
        Assert.Equal("candidate", Hint(item, settings).Status);
        Assert.False(Hint(item, settings).ActionAuthorized);
        Assert.Equal("review", Hint(item, settings with { Container = 2 }).Status);
        Assert.Equal("review", Hint(item with { Enabled = false }, settings).Status);
        Assert.Equal("ambiguous", Hint(item, item, settings).Status);
        Assert.Equal("gap", Hint(settings).Status);
        Assert.Equal("incomplete", SurfaceStudy.Suggest(SurfaceIntent.Settings, "纸船", [settings], false, true).Status);
        Assert.Equal("review", SurfaceStudy.Suggest(SurfaceIntent.Exit, "纸船", [item, settings], true, false).Status);
    }
}

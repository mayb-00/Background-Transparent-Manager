using BTM.Core;
using Xunit;

public class PreferenceCourseTests
{
    private static PreferenceFrame[] Trial() => new[] { 1, 1, 1, 2, 2, 2, 3 }.Select((generation, i) =>
    {
        bool enabled = i is 0 or >= 4;
        var sample = new PreferenceSample(new('a', 64), enabled ? new string('b', 64) : null, enabled, false, 5000 * i, true);
        return new PreferenceFrame(generation, sample, "reviewed-crop", new(enabled ? 'c' : 'd', 64));
    }).ToArray();

    [Fact]
    public void NeedsBothFreshLaunchesAndIndependentDelays()
    {
        var path = Trial();
        for (int n = 0; n < path.Length; n++)
        {
            var v = PreferenceCourse.Review(path[..n]);
            Assert.Equal("pending", v.State);
            Assert.False(v.Candidate || v.ActionAuthorized);
        }
        Assert.Equal(new CourseVerdict("restored-after-reopen", "knowledge.propose", true), PreferenceCourse.Review(path));
        Assert.False(PreferenceCourse.Review(path).ActionAuthorized);
        Assert.False(PreferenceCourse.Review([.. path, path[6]]).Candidate);
        foreach (int i in new[] { 2, 5 })
        {
            var data = Trial();
            data[i] = data[i] with { Sample = data[i].Sample with { Ms = data[i].Sample.Ms - 1 } };
            Assert.Equal("retain", PreferenceCourse.Review(data).State);
        }
    }

    [Fact]
    public void RejectsStaleEvidenceOrOversizeGroup()
    {
        var rows = Trial();
        rows[6] = rows[6] with { Sample = rows[6].Sample with { Ms = 3600000 } };
        Assert.True(PreferenceCourse.Review(rows).Candidate);
        rows[6] = rows[6] with { Sample = rows[6].Sample with { Ms = 3600001 } };
        Assert.Equal("retain", PreferenceCourse.Review(rows).State);
        var group = Enumerable.Range(1, 61).Select(i => new DeskPin(i, 100, "paper.exe", 0)).ToArray();
        Assert.Equal("incomplete", QuietReview.Compare(group, []));
        Assert.Equal("empty-sample", QuietReview.Compare(group[..60], []));
    }

    [Fact]
    public void RejectsCaseOnlyVisualDifference()
    {
        var rows = Trial();
        for (int i = 1; i <= 3; i++) rows[i] = rows[i] with { Surface = rows[0].Surface.ToUpperInvariant() };
        Assert.Equal("retain", PreferenceCourse.Review(rows).State);
    }

    [Fact]
    public void NoFrameCanSkipIdentityAndEvidenceChecks()
    {
        var rows = Trial();
        for (int i = 0; i < rows.Length; i++)
        {
            var f = rows[i];
            foreach (var broken in new[] { f with { Session = 4 }, f with { Surface = "" }, f with { Source = "guess" },
                f with { Sample = f.Sample with { Registration = new string('e', 64) } },
                f with { Sample = f.Sample with { Identity = new string('f', 64) } },
                f with { Sample = f.Sample with { Complete = false } }, f with { Sample = f.Sample with { Enabled = null } },
                f with { Sample = f.Sample with { Overlay = true } } })
            {
                rows[i] = broken;
                Assert.Equal(new CourseVerdict("retain", "research.stop"), PreferenceCourse.Review(rows));
            }
            rows[i] = f;
        }
    }

    [Fact]
    public void SelectedTabDisambiguatesPageButCannotInferAToggle()
    {
        var tab = new PublicControl("通用", SurfaceRole.Tab, 1, true, null, true);
        var title = new PublicControl("通用", SurfaceRole.Label, 2, true, null);
        ResearchRoute Route(params PublicControl[] controls) => ResearchRoute.Login("纸船", controls, true, false);
        Assert.Equal("visual-review", Route(tab).Stage);
        Assert.Equal("visual-review", Route(tab, title).Stage);
        Assert.Equal("ambiguous", Route(tab, title, tab with { Label = "常规", Selected = false }).Advice.Status);
        Assert.Null(Route(tab, title).Advice.Checked);
        Assert.Equal("ambiguous", Route(tab with { Selected = null }, title).Advice.Status);
        Assert.Equal("ambiguous", Route(tab, tab).Advice.Status);
        Assert.Equal("ambiguous", Route(tab, title with { Label = "常规" }).Advice.Status);
        var toggle = new PublicControl("开机启动", SurfaceRole.Toggle, 4, true, false);
        Assert.False(Route(toggle).Advice.Checked);
        Assert.False(Route(toggle).ActionAuthorized);
        Assert.Equal("review", Route(toggle with { Checked = null }).Advice.Status);
        Assert.Equal("incomplete", ResearchRoute.Login("纸船", [toggle], false, false).Advice.Status);
        Assert.Equal("settings", ResearchRoute.Login("纸船", [title with { Label = "设置" }, title with { Label = "退出" }], true, true).Stage);
    }

    [Fact]
    public void FewerProcessesCanStillMeanReplacement()
    {
        DeskPin a = new(1, 100, "paper.exe", 123), b = new(2, 110, "worker.exe", 0);
        Assert.Equal("same-sample", QuietReview.Compare([a, b], [b, a]));
        Assert.Equal("empty-sample", QuietReview.Compare([a], []));
        Assert.Equal("incomplete", QuietReview.Compare([], []));
        Assert.Equal("incomplete", QuietReview.Compare([a], [a, a]));
        Assert.Equal("subset-sample", QuietReview.Compare([a, b], [b]));
        foreach (var changed in new[] { a with { Window = 0 }, b with { Created = 111 }, b with { Parent = 4 }, a with { File = "other.exe" } })
            Assert.Equal("retain-changed", QuietReview.Compare([a, b], [changed]));
    }
}

using System.Text;
using System.Text.Json;
using Xunit;

namespace BTM.Core.Tests;

public sealed class StudyTests
{
    private static readonly StudyRule Card = new(1, "player", "Example\\Player", "Example Co", "1.0",
        [new("player.exe", Role.Main, "main"), new("tool.exe", Role.Background, "tool")], ["Cache"]);
    private static readonly ObservedProcess Main = new(2, 100, 0, Role.Main, "main", 12000, 100, true);
    private static readonly ObservedProcess Helper = new(3, 101, 2, Role.Background, "tool", 5000, 200, false);
    private static StudyPoint At(int seconds, params ObservedProcess[] items) => new(DateTimeOffset.UnixEpoch.AddSeconds(seconds), items, true, 0, "1.0");

    [Fact]
    public void DemonstrationUsesIndependentTimelinesAndNoPhysicalIdentifiers()
    {
        var cards = StudyExample.Cards();
        Assert.True(cards[0].Shares(cards[1]));
        var series = new StudySeries();
        foreach (var p in StudyExample.Samples(0)) series.Add(p);
        Assert.Equal(2, series.Starts);
        Assert.Equal(1, series.Returns);
        Assert.Equal(TimeSpan.FromSeconds(35), series.Background);
        Assert.True(series.Last!.BackgroundBytes > 0);
        Assert.True(series.BackgroundCpu > 0);
        Assert.True(series.Cpu > series.BackgroundCpu);
        Assert.Equal(RuntimeState.Absent, StudyExample.Samples(1)[^1].State);
    }

    [Fact]
    public void KnowledgeChangesAreIndependentAndReportDependencies()
    {
        var restored = StudyRule.Decode(Card.Encode());
        Assert.Empty(restored.Diff(Card));
        Assert.Equal(["版本"], restored.Diff(Card with { Version = "2.0" }));
        var other = Card with { Folder = "Different" };
        Assert.True(restored.Shares(other));
        Assert.False(restored.Shares(other with { Services = [] }));
        Assert.True(restored.Shares(Card with { Components = [new("different.exe", Role.Main, "new"), Card.Components[1]], Services = [] }));
        Assert.Throws<JsonException>(() => StudyRule.Decode(Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(Card.Encode()).Replace("{", "{\"Script\":1,"))));
        Assert.Throws<InvalidDataException>(() => StudyRule.Decode(new byte[65537]));
    }
    [Theory]
    [InlineData("..\\outside")]
    [InlineData("\\server")]
    [InlineData("D:\\data")]
    [InlineData("test:")]
    [InlineData("CON")]
    [InlineData("com1.txt")]
    [InlineData("app.")]
    public void RejectsUnscopedCandidate(string folder) => Assert.Throws<InvalidDataException>(() => (Card with { Folder = folder }).Validate());

    [Fact]
    public void ASecondCardCanVetoButNeverGrantOwnership()
    {
        var host = Rule.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "example.json")));
        var rules = new SessionRule("settings.json", "stage.exe", [], [new("{version}\\tool.exe", "test")]);
        var other = Card with { Folder = Card.Folder + "\\1.0" };
        Assert.True(other.Conflicts(host, rules, "1.0"));
        Assert.False(other.Conflicts(host, rules, "2.0"));
        Assert.False(Card.Conflicts(host, rules, "1.0"));
    }

    [Fact]
    public void ResourceTrendsDoNotChargeInitialProcessesOrGaps()
    {
        var series = new StudySeries();
        series.Add(At(1, Main, Helper));
        series.Mark();
        Assert.Equal(0, series.Starts);
        Assert.Contains("main → tool", series.Last!.Graph()[1]);
        series.Add(At(6, Helper));
        Assert.Equal(-12000, series.Difference);
        Assert.Null(series.Cpu);
        series.Add(At(11, Helper with { CpuTicks = 500 }));
        Assert.True(series.Cpu > 0);
        Assert.Equal(TimeSpan.FromSeconds(5), series.Background);
        series.Add(At(16, Helper with { Created = 200 }));
        series.Add(At(50, Helper));
        Assert.Null(series.Cpu);
        Assert.Equal(TimeSpan.FromSeconds(5), series.Background);
        series.Add(At(55) with { Complete = false });
        Assert.Null(series.Last.Bytes);
        Assert.Null(series.Difference);
        Assert.Null(series.Samples.Last().Bytes);
    }
    [Fact]
    public void ReappearanceIsNotAutomaticallyAttributedToStartup()
    {
        var series = new StudySeries();
        series.Add(At(1));series.Add(At(2, Main));series.Add(At(3));series.Add(At(4, Main with { Created = 400 }));
        Assert.Equal(2, series.Starts);
        Assert.Equal(1, series.Returns);
        series.Add(At(5, Main) with { Enabled = 2 });
        Assert.Contains(series.Events, e => e.Contains("自启入口增加"));
        for (int i = 6; i < 500; ++i) series.Add(i % 2 == 0 ? At(i, Helper) : At(i));
        Assert.Equal(200, series.Events.Count);
        Assert.Equal(45, series.Samples.Count);
    }
    [Fact]
    public void IdReuseAndUnknownSamplesDoNotInventParentage()
    {
        Assert.Contains("来源未核实", At(4, Main with { Created = 500 }, Helper).Graph()[1]);
        Assert.Equal(RuntimeState.MainHidden, At(4, Main with { Visible = false }).State);
        Assert.Equal(RuntimeState.Visible, At(4, Main).State);
        Assert.Equal(RuntimeState.Tray, At(4, Helper with { Role = Role.Tray }).State);
        Assert.Equal(RuntimeState.Uncertain, (At(4, Main) with { Complete = false }).State);
    }
}

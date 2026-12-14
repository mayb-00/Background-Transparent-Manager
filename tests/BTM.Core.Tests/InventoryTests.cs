using BTM.Core;
using Xunit;

namespace BTM.Tests;

public class InventoryTests
{
    private static AppSnapshot Snapshot(Installation state = Installation.Verified) => new(DateTimeOffset.UnixEpoch,
        "Example", new(state, null, null, ""), false, [], [], []);
    private static Entry Entry(Startup status, bool? running = null) => new("sample", "sample", "sample", status, "", running);

    [Fact]
    public void NotFoundIsNotUnreadable()
    {
        Assert.Equal(Activity.NotInstalled, Snapshot(Installation.NotFound).Activity);
        Assert.Equal(Activity.Uncertain, Snapshot(Installation.Uncertain).Activity);
        var incomplete = Snapshot() with { Warnings = ["access denied"] };
        Assert.Equal(Activity.Uncertain, incomplete.Activity);
    }
    [Fact]
    public void ConfigurationAndRuntimeAreIndependent()
    {
        var s = Snapshot() with { Entries = [Entry(Startup.Missing), Entry(Startup.Enabled), Entry(Startup.Enabled, false), Entry(Startup.Manual, false)] };
        Assert.Equal(2, s.Enabled);
        Assert.Equal(Activity.NotObserved, s.Activity);
        var running = s with { Entries = [Entry(Startup.Manual, true), Entry(Startup.Disabled)] };
        Assert.Equal(0, running.Enabled);
        Assert.Equal(1, running.ServicesRunning);
        Assert.Equal(Activity.Background, running.Activity);
        Assert.Empty(running.Processes);
    }
    [Fact]
    public void UnknownEntriesAreNotEnabledOrSafe()
    {
        var s = Snapshot() with { Entries = [Entry(Startup.Mismatch), Entry(Startup.Unknown)] };
        Assert.Equal(2, s.Uncertain); Assert.Equal(0, s.Enabled); Assert.Equal(Activity.Uncertain, s.Activity);
    }
    [Theory]
    [InlineData(Role.Main, Activity.Main)]
    [InlineData(Role.Tray, Activity.Tray)]
    [InlineData(Role.Background, Activity.Background)]
    public void RoleIsNotUserIntent(Role role, Activity expected)
    {
        var s = Snapshot() with { Processes = [new(1, "app.exe", role, "sample", "sample")] };
        Assert.Equal(expected, s.Activity);
    }
    [Theory]
    [InlineData(@"C:\Example\helper.exe", false, false)]
    [InlineData(@"C:\Example2\helper.exe", true, false)]
    [InlineData(@"C:\Example\helper.exe.bak", true, false)]
    [InlineData(@"c:\example\HELPER.exe", true, true)]
    public void SameNameDoesNotImplyOwnership(string path, bool signed, bool expected) =>
        Assert.Equal(expected, Attribution.Matches(path, @"C:\Example\helper.exe", _ => signed));

    [Theory]
    [InlineData("\"C:\\My App\\a.exe\" --tray", true)]
    [InlineData(@"C:\My App\a.exe --tray", true)]
    [InlineData(@"C:\My App\a.exe2 --tray", false)]
    [InlineData(@"C:\My App\a.exe--tray", false)]
    [InlineData(@"C:\My App\a.exe --tray --extra", false)]
    [InlineData(@"other.exe C:\My App\a.exe --tray", false)]
    public void RunRequiresExactCommand(string line, bool expected) =>
        Assert.Equal(expected, Attribution.RunCommand(line, @"C:\My App\a.exe", "--tray"));

    [Fact]
    public void UnknownStartupOverridesAreNotGuessed()
    {
        Assert.Equal(Startup.Enabled, Attribution.RunApproval(null));
        byte[] data = new byte[12]; data[0] = 3;
        Assert.Equal(Startup.Disabled, Attribution.RunApproval(data));
        data[0] = 2; Assert.Equal(Startup.Enabled, Attribution.RunApproval(data));
        data[0] = 0x80; Assert.Equal(Startup.Unknown, Attribution.RunApproval(data));
        Assert.Equal(Startup.Unknown, Attribution.RunApproval([2]));
    }
    [Theory]
    [InlineData(2, Startup.Enabled)]
    [InlineData(3, Startup.Manual)]
    [InlineData(4, Startup.Disabled)]
    [InlineData(1, Startup.Unknown)]
    public void ServiceTypes(int raw, Startup expected) => Assert.Equal(expected, Attribution.ServiceMode(raw));

    private const string Action = "<Exec><Command>helper.exe</Command><Arguments>-task</Arguments></Exec>";
    private static TaskDescription TaskWith(string triggers, bool enabled = true, string actions = Action) =>
        TaskDescription.Read($"<Task xmlns='urn:test'><Triggers>{triggers}</Triggers><Actions>{actions}</Actions></Task>", enabled, "helper.exe", "-task");
    [Fact]
    public void TaskHasOneStatusEvenWithSeveralTriggers()
    {
        var task = TaskWith("<LogonTrigger/><CalendarTrigger><Repetition><Interval>PT1H</Interval></Repetition></CalendarTrigger>");
        Assert.Equal(Startup.Enabled, task.Status);
        Assert.Contains("登录", task.Reason); Assert.Contains("每小时", task.Reason);
        Assert.Equal(Startup.Disabled, TaskWith("<LogonTrigger/>", false).Status);
        Assert.Equal(Startup.Manual, TaskWith("<LogonTrigger><Enabled>false</Enabled></LogonTrigger>").Status);
        Assert.Equal(Startup.Unknown, TaskWith("<NewTrigger/>").Status);
        Assert.Equal(Startup.Mismatch, TaskWith("<LogonTrigger/>", true, Action + Action).Status);
        Assert.Equal(Startup.Mismatch, TaskWith("<LogonTrigger/>", true, Action.Replace("helper", "other")).Status);
    }
    private static string Sample => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "example.json"));
    [Fact] public void PublicSampleIsValid() => Assert.Equal("player.exe", Rule.Parse(Sample).Main);
    [Theory]
    [InlineData("player.exe", "../player.exe")]
    [InlineData("player.exe", "C:/player.exe")]
    [InlineData("player.exe", "..\\\\player.exe")]
    [InlineData("Main", "Tray")]
    [InlineData("schema", "script")]
    [InlineData("\"schema\": 1", "\"schema\": 2")]
    public void RejectInvalidRules(string source, string replacement)
    {
        var ex = Record.Exception(() => Rule.Parse(Sample.Replace(source, replacement)));
        Assert.True(ex is InvalidDataException or System.Text.Json.JsonException);
    }
}

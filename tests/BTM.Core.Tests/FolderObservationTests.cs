using BTM.Core;
using Xunit;

namespace BTM.Core.Tests;

public class FolderObservationTests
{
    private static readonly FolderMember Main = new("main.exe", 10, 20);
    private static readonly FolderMember Child = new("other.exe", 12, 22);
    private static FolderObservation Capture(params FolderMember[] rows) => new("scope", Main.File, rows, 0);

    [Fact]
    public void CountsSurvivorsAndPidReuseSeparately()
    {
        var first = Capture(Main, Child);
        var now = Capture(Child, Main with { Created = 40 });
        var text = now.Describe(first);
        Assert.Contains("main.exe · 两次均见 0，仅本次见 1", text);
        Assert.Contains("other.exe · 两次均见 1，仅本次见 0", text);
        Assert.Contains("本次未匹配 1", text);
        Assert.False(now.ActionAuthorized);
    }

    [Fact]
    public void UnreadableDoesNotProveAbsence()
    {
        var info = new FolderObservation("scope", Main.File, [], 1);
        var text = info.Describe(Capture(Child));
        Assert.Contains("未能核实", text);
        Assert.Contains("不一定已退出", text);
        Assert.Contains("不代表后台完全干净", text);
        Assert.Contains("比较范围不完整", Capture().Describe(info));
    }

    [Fact]
    public void RejectMixedTargetAndDuplicatePid()
    {
        Assert.Throws<InvalidOperationException>(() => Capture().Describe(new("different", Main.File, [], 0)));
        Assert.Throws<InvalidOperationException>(() => Capture().Describe(new("scope", Child.File, [], 0)));
        Assert.Throws<InvalidOperationException>(() => Capture(Main with { File = "MAIN.exe" }).Describe(Capture(Main)));
        Assert.Throws<InvalidOperationException>(() => Capture(Child with { File = "Other.exe" }).Describe(Capture(Child)));
        Assert.Throws<InvalidDataException>(() => Capture(Main, Main));
        Assert.Throws<InvalidDataException>(() => Capture(Child with { File = "..\\a.exe" }));
        Assert.Throws<InvalidDataException>(() => Capture(Child with { File = "bad\u202e.exe" }));
    }
}

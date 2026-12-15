using BTM.Core;
using Xunit;

namespace BTM.Tests;
public class SessionTests
{
    private const string Current = "{\"app_name\":\"example\",\"cur_path\":\"1.2.3\"}";
    [Fact]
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
    public void MainAndTrayMustBothExitNormally(int? main, int? tray, int seconds, bool ok) =>
        Assert.Equal(ok, SessionPolicy.CleanExit(main, tray, TimeSpan.FromSeconds(seconds)));
    [Fact]
    public void OnlyCurrentSessionAndExactBackgroundRole()
    {
        const string path = @"C:\Apps\Example\widget.exe";
        bool Test(string args = "--pet", int session = 2, bool user = true, int created = 10) =>
            SessionPolicy.Owned(path, "--pet", $"\"{path}\" {args}", user, session, 2, created, 5, 20);
        Assert.True(Test());
        Assert.False(Test("--renderer"));Assert.False(Test("--pet --other"));
        Assert.False(Test(session:3));Assert.False(Test(user:false));
        Assert.False(Test(created:4));Assert.False(Test(created:21));
    }
}

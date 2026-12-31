using BTM.Core;
using Xunit;

namespace BTM.Core.Tests;

public sealed class PlayerSurfaceTests
{
    [Theory]
    [InlineData(0, 0, false, false)]
    [InlineData(2, 2, false, false)]
    [InlineData(242, 91, false, false)]
    [InlineData(237, 39, true, true)]
    [InlineData(2257, 1412, false, true)]
    [InlineData(2072, 1497, false, true)]
    public void MenuAndFocusSurfacesAreNotPlayerEvidence(int width, int height, bool minimized, bool expected) =>
        Assert.Equal(expected, PlayerSurface.Candidate("qqlive", "EVO_WidgetWin_0", width, height, minimized));

    [Fact]
    public void RequireTheMatchingApplicationAndClass()
    {
        const string player = "244BF600-9015-42B0-A566-67F4EF764FB6";
        Assert.True(PlayerSurface.Candidate("iqiyi", player, 2010, 1131, false));
        Assert.False(PlayerSurface.Candidate("qqlive", player, 2010, 1131, false));
        Assert.False(PlayerSurface.Candidate("iqiyi", "GeePlayerMask", 2010, 1131, false));
        Assert.False(PlayerSurface.Candidate("other", "EVO_WidgetWin_0", 1920, 1080, false));
    }
}

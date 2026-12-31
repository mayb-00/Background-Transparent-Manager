using BTM.Core;
using Xunit;

namespace BTM.Core.Tests;

public class NativeInputPairTests
{
    [Theory]
    [InlineData(-1, 0, "D")]
    [InlineData(0, 0, "")]
    [InlineData(1, -1, "DR")]
    [InlineData(1, 0, "DR")]
    [InlineData(1, 1, "DR")]
    [InlineData(2, 0, "D")]
    [InlineData(3, 0, "D")]
    public void UncertainOrPartialInputPreservesReceiptBeforeRelease(int pair, int up, string expected)
    {
        string order = "";
        var error = Record.Exception(() => NativeInputPair.Send(
            () => pair < 0 ? throw new IOException() : (uint)pair,
            () => { order += "R"; return up < 0 ? throw new IOException() : (uint)up; },
            () => order += "D"));
        Assert.Equal(expected, order);
        Assert.Equal(pair == 2, error == null);
    }

    [Fact]
    public void PartialInputStillReleasesIfNotificationFails()
    {
        int releases = 0;
        Assert.Throws<InvalidOperationException>(() => NativeInputPair.Send(() => 1,
            () => { releases++; return 1; }, () => throw new InvalidOperationException()));
        Assert.Equal(1, releases);
    }
}

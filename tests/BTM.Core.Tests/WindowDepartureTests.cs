using BTM.Core;
using Xunit;

public class WindowDepartureTests
{
    private static readonly DeskPin Visible = new(12, 2, "app", 80, 4), Hidden = Visible with { Window = 0, WindowThread = 0 };
    private static readonly DeskPin Helper = new(23, 3, "helper", 0, 0, 12);

    [Fact]
    public void TheOriginalWindowIsTheOnlyPermittedChange()
    {
        DeskPin[] original = [Visible, Helper], hidden = [Helper, Hidden];
        foreach (var gap in new long[] { -1, 4999, 5000, 15000, 15001 })
        foreach (bool interrupt in new[] { false, true })
            Assert.Equal(!interrupt && gap is >= 5000 and <= 15000 ? "window-gone-group-present" : "retain-changed",
                WindowDeparture.Review(original, hidden, hidden, gap, interrupt));
        DeskPin[][] invalid = [[], [Hidden], [Hidden, Helper, Helper], original, [Helper, Hidden with { Created = 99 }],
            [Hidden, Helper with { Parent = 13 }], [Helper, Visible with { Window = 99 }], [Helper, Hidden with { WindowThread = 4 }]];
        foreach (var changed in invalid)
        {
            Assert.Equal("retain-changed", WindowDeparture.Review(original, hidden, changed, 5100, false));
            Assert.Equal("retain-changed", WindowDeparture.Review(original, changed, hidden, 5100, false));
        }
        Assert.False(WindowDeparture.Matches(hidden, hidden));
        Assert.False(WindowDeparture.Matches([Visible, Helper with { Window = 30, WindowThread = 5 }], hidden));
    }
}

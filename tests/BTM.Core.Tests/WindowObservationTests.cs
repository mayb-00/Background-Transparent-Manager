using BTM.App;
using Xunit;

namespace BTM.Core.Tests;

public class WindowObservationTests
{
    [Theory, Trait("Case", "EXIT-06")]
    [InlineData(true, 7, 7, 42, 7, 42, true, "visible")]
    [InlineData(true, 7, 7, 42, 7, 42, false, "hidden")]
    [InlineData(true, 7, 0, 0, 0, 0, false, "unresolved")]
    [InlineData(true, 7, 7, 42, 0, 0, false, "unknown")]
    [InlineData(true, 7, 0, 0, 7, 42, false, "unknown")]
    [InlineData(true, 7, 7, 42, 7, 43, true, "unknown")]
    [InlineData(true, 7, 8, 42, 8, 42, false, "unknown")]
    [InlineData(true, 0, 0, 0, 0, 0, false, "unknown")]
    [InlineData(false, 7, 7, 42, 7, 42, true, "unknown")]
    public void VisibilityRequiresStableOwner(bool live, int thread, int before, int first,
        int after, int last, bool visible, string expected)
    {
        if (!OperatingSystem.IsWindows()) return;
        Assert.Equal(expected, WindowGate.Classify(live, 42, (uint)thread, (uint)before, (uint)first,
            (uint)after, (uint)last, visible));
    }
}

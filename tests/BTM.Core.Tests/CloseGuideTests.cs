using BTM.Core;
using Xunit;

public class CloseGuideTests
{
    [Theory]
    [InlineData(CloseMode.Confirm, CloseMode.Direct)]
    [InlineData(CloseMode.Direct, CloseMode.Confirm)]
    public void AnchorsFirstKnownSampleOnlyWithinThisGuide(CloseMode start, CloseMode other)
    {
        var guide = new CloseGuide();
        Assert.Equal(GuideReading.Unknown, guide.Observe((CloseMode)99));
        Assert.Equal(CloseMode.Unknown, guide.Alternative);
        Assert.Equal(GuideReading.Initial, guide.Observe(start));
        Assert.Equal(GuideReading.Unknown, guide.Observe(CloseMode.Unknown));
        Assert.Equal(GuideReading.Initial, guide.Observe(start));
        Assert.Equal(other, guide.Alternative);
        Assert.Equal(GuideReading.Alternative, guide.Observe(other));
        Assert.Equal(GuideReading.Unknown, guide.Observe(CloseMode.Unknown));
        Assert.Equal(GuideReading.BackAtInitial, guide.Observe(start));
        Assert.Equal(GuideReading.Alternative, guide.Observe(other));
        Assert.Equal(start, guide.Initial);
        Assert.Equal(GuideReading.Initial, new CloseGuide().Observe(other));
    }
}

using BTM.Core;
using Xunit;

namespace BTM.Core.Tests;

public class ImageBoundaryTests
{
    private const string Target = @"\Device\HarddiskVolume1\Paper\helper.exe";
    private const string Other = @"\Device\HarddiskVolume10\Ink\helper.exe";

    [Fact] public void OnlyStableDistinctLocalVolumesAreExcluded()
    {
        Assert.True(ImageBoundary.OtherVolume(Target, Other, Other, "HELPER.exe"));
        Assert.False(ImageBoundary.OtherVolume(Target, Other, Target, "helper.exe"));
        Assert.False(ImageBoundary.OtherVolume(Target, Other, Other, "other.exe"));
        Assert.False(ImageBoundary.OtherVolume(null, Other, Other, "helper.exe"));
        Assert.False(ImageBoundary.OtherVolume(Other.ToLowerInvariant(), Other, Other, "helper.exe"));
    }
    [Fact] public void IdentityMustPrecedeSnapshotAndSurviveBothReads()
    {
        var scan = DateTime.UtcNow;
        var born = scan.AddMinutes(-1);
        Assert.True(ImageBoundary.StableInstance(scan, born, born));
        Assert.False(ImageBoundary.StableInstance(scan, born, born.AddTicks(1)));
        Assert.False(ImageBoundary.StableInstance(scan, born, null));
        Assert.False(ImageBoundary.StableInstance(scan, null, null));
        Assert.False(ImageBoundary.StableInstance(scan.ToLocalTime(), born, born));
        Assert.True(ImageBoundary.StableInstance(scan, scan.AddSeconds(-1), scan.AddSeconds(-1)));
        Assert.False(ImageBoundary.StableInstance(scan, scan.AddMilliseconds(-999), scan.AddMilliseconds(-999)));
        Assert.False(ImageBoundary.StableInstance(scan, scan, scan));
        Assert.False(ImageBoundary.StableInstance(scan, scan.AddSeconds(1), scan.AddSeconds(1)));
    }
    [Theory]
    [InlineData(null)]
    [InlineData(@"\Device\HarddiskVolume1\Another\helper.exe")]
    [InlineData(@"\Device\HarddiskVolumeShadowCopy3\helper.exe")]
    [InlineData(@"\Device\Mup\server\share\helper.exe")]
    [InlineData(@"\Device\HarddiskVolume2\..\helper.exe")]
    [InlineData(@"\Device\HarddiskVolume2\alt:helper.exe")]
    [InlineData(@"\Device\HarddiskVolume2\nothelper.exe")]
    [InlineData(@"C:\App\helper.exe")]
    public void UnknownOrAmbiguousIsNotAnExclusion(string? path) =>
        Assert.False(ImageBoundary.OtherVolume(Target, path, path, "helper.exe"));
}

using BTM.Core;
using Xunit;

public sealed class StudyPinTests
{
    private const string Version = "1.2.30.0";
    private static readonly string Image = new('a', 64);
    private static readonly string Hash = new('9', 64);
    private static readonly StudyPin App = new("Tool/App.exe", Image, null, null);
    private static readonly StudyPin Bundle = App with { Resource = "Tool/data/omni.ja", ResourceHash = Hash };

    [Theory]
    [InlineData("omni.ja")]
    [InlineData("data/file-1.zip")]
    [InlineData("lib/my_app.JAR")]
    public void OnlyFirstDirectoryMustMatch(string resource)
    {
        var pin = new StudyPin("My Tool.2/bin/App.EXE", Image, "my tool.2/" + resource, Hash);
        Assert.True(pin.Valid());
    }

    [Theory]
    [InlineData("")]
    [InlineData("/Tool/")]
    [InlineData("//server/share/")]
    [InlineData(@"\\server\share\")]
    [InlineData("C:/Tool/")]
    [InlineData("Tool\\bin/")]
    [InlineData("Tool//")]
    [InlineData("Tool/./")]
    [InlineData("Tool/../")]
    [InlineData("Tool/.hidden/")]
    [InlineData("Tool/bin./")]
    [InlineData("Tool/ bin/")]
    [InlineData("Tool/bin /")]
    [InlineData("Tool/bin:stream/")]
    [InlineData("Tool/工具/")]
    [InlineData("Tool/a+b/")]
    [InlineData("Tool/a\nb/")]
    [InlineData("CON/")]
    [InlineData("Tool/prn.txt/")]
    [InlineData("Tool/Aux /")]
    [InlineData("Tool/nUL .data/")]
    [InlineData("Tool/com1/")]
    [InlineData("Tool/LPT9.a.b/")]
    public void RejectsUnsafeSegmentsInEitherPath(string prefix)
    {
        Assert.False((App with { Entry = prefix + "App.exe" }).Valid());
        Assert.False((Bundle with { Resource = prefix + "data.zip" }).Valid());
    }

    [Fact]
    public void RequiresExecutableAndOptionalSameRootArchiveWithDigest()
    {
        Assert.True(App.Valid());
        Assert.False((App with { Entry = null! }).Valid());
        Assert.False((App with { Entry = "Tool/App.dll" }).Valid());
        Assert.False((App with { Entry = "Tool/CON.exe" }).Valid());
        Assert.False((Bundle with { Resource = "Toolbox/data.zip" }).Valid());
        Assert.False((Bundle with { Resource = "Tool/data.zip.exe" }).Valid());
        Assert.False((Bundle with { Resource = "Tool/.jar" }).Valid());
        Assert.False((Bundle with { Resource = null }).Valid());
        Assert.False((Bundle with { ResourceHash = null }).Valid());
    }

    [Fact]
    public void OnlyCompleteLowercaseDigestsAreEvidence()
    {
        foreach (string? bad in new string?[] { null, "", Image[1..], Image + "0", Image.ToUpperInvariant(), Image[1..] + "g" })
        {
            Assert.False((App with { Image = bad! }).Valid());
            Assert.False((Bundle with { ResourceHash = bad }).Valid());
            Assert.Equal(StudyMatch.Unknown, Bundle.Compare(Version, Version, bad, Hash));
            Assert.Equal(StudyMatch.Unknown, Bundle.Compare(Version, Version, Image, bad));
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1.2.3")]
    [InlineData("1.2.3.4.5")]
    [InlineData("1..3.4")]
    [InlineData("1.2.3.")]
    [InlineData("+1.2.3.4")]
    [InlineData(" 1.2.3.4")]
    [InlineData("1.2.3.4\n")]
    [InlineData("1.2.3.４")]
    [InlineData("0.0.0.0")]
    [InlineData("1.65536.3.4")]
    public void InvalidVersionsOverrideOtherDifferences(string? bad)
    {
        Assert.Equal(StudyMatch.Unknown, App.Compare(bad!, Version, Hash, null));
        Assert.Equal(StudyMatch.Unknown, App.Compare(Version, bad, Hash, null));
    }

    [Fact]
    public void ComparesAllPinnedValuesOnlyWithCompleteEvidence()
    {
        Assert.Equal(StudyMatch.Same, App.Compare(Version, Version, Image, null));
        Assert.Equal(StudyMatch.Same, Bundle.Compare(Version, Version, Image, Hash));
        Assert.Equal(StudyMatch.Changed, Bundle.Compare(Version, "1.2.30.1", Image, Hash));
        Assert.Equal(StudyMatch.Changed, Bundle.Compare(Version, Version, Hash, Hash));
        Assert.Equal(StudyMatch.Changed, Bundle.Compare(Version, Version, Image, Image));
        Assert.Equal(StudyMatch.Unknown, App.Compare(Version, Version, Image, Hash));
        Assert.Equal(StudyMatch.Unknown, (App with { Entry = "App.exe" }).Compare(Version, Version, Image, null));
    }
}

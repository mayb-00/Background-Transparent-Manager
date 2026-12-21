using System.Text;
using System.Text.Json;
using Xunit;

namespace BTM.Core.Tests;

public sealed class RuleReviewTests
{
    private static string Sample => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "example.json"));
    private static Rule Read(string text) => RuleReview.Read(new MemoryStream(Encoding.UTF8.GetBytes(text)));

    [Fact]
    public void DescribesDeclarationsNotLocalProcesses()
    {
        var rule = Read("\uFEFF" + Sample);
        Assert.Equal(new RuleReview(3, 1, 1, 2, 0), RuleReview.Describe(rule));
        Assert.Empty(RuleReview.Changes(rule, Read(Sample)));
        Assert.Empty(RuleReview.Changes(rule, rule with { Programs = [.. rule.Programs.Reverse()] }));
        Assert.Equal(["services"], RuleReview.Changes(rule, rule with { Services = [.. rule.Services.Reverse()] }));
    }

    [Fact]
    public void ReportsSeparateEvidenceAreasWithoutDisclosingValues()
    {
        var rule = Read(Sample);
        var next = rule with
        {
            DisplayName = "new label", Signer = "private", TestedVersions = ["1.0"],
            Programs = [rule.Programs[0], rule.Programs[2]],
            Run = rule.Run with { Arguments = "private" }, Task = rule.Task with { Path = "private" }, Services = []
        };
        Assert.Equal(["display-name", "installation", "version-coverage", "programs", "login", "scheduled-task", "services"],
            RuleReview.Changes(rule, next));
        Assert.DoesNotContain("private", JsonSerializer.Serialize(RuleReview.Describe(next)));
        Assert.Equal(["login"], RuleReview.Changes(rule, rule with { Run = next.Run }));
        Assert.Equal(["scheduled-task"], RuleReview.Changes(rule, rule with { Task = next.Task }));
    }

    [Fact]
    public void EnforcesByteLimitAndRejectsInvalidUtf8()
    {
        var atLimit = Sample + new string(' ', 65536 - Encoding.UTF8.GetByteCount(Sample));
        Assert.Equal("player.exe", Read(atLimit).Main);
        Assert.Throws<InvalidDataException>(() => Read(atLimit + " "));
        Assert.Throws<DecoderFallbackException>(() => RuleReview.Read(new MemoryStream([0xff, 0xff])));
    }

    [Theory]
    [InlineData("\"schema\":", "\"Schema\":1,\"schema\":")]
    [InlineData("\"role\":", "\"ROLE\":\"Main\",\"role\":")]
    [InlineData("\"value\":", "\"value\":\"dup\",\"value\":")]
    [InlineData("\"Tray\"", "\"Tray, Background\"")]
    public void RejectsAmbiguousFieldsBeforeScanning(string from, string to)
    {
        Assert.Throws<InvalidDataException>(() => Read(Sample.Replace(from, to)));
    }
}

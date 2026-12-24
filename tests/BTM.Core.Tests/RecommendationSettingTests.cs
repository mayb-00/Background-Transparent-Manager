using System.Text;
using BTM.Core;
using Xunit;

public class RecommendationSettingTests
{
    private static readonly byte[] Scope = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
    private const string Key = "extensions.ignoreRecommendations";

    [Theory]
    [InlineData("{}")]
    [InlineData("\uFEFF // before\r\n { /* empty */ } // end")]
    [InlineData("{\"editor.fontSize\":14, // example\n}")]
    [InlineData("{\"other\": [{\"a\":true},[]], \"文本\":\"false\"}")]
    public void MissingReturnsToMissingWithoutReformatting(string text)
    {
        var input = Encoding.UTF8.GetBytes(text);
        var plan = RecommendationSetting.Preview(input, Scope);
        Assert.Equal(RecommendationOrigin.Missing, plan.Origin);
        var (changed, receipt) = plan.Prepare(input, Scope);
        Assert.Equal(100, receipt.Length);
        Assert.Equal(RecommendationOrigin.AlreadyTrue, RecommendationSetting.Preview(changed, Scope).Origin);
        Assert.Equal(SettingReturn.Changed, RecommendationSetting.Recover(changed, Scope, receipt, out var restored));
        Assert.Equal(input, restored);
        Assert.Equal(SettingReturn.Original, RecommendationSetting.Recover(input, Scope, receipt, out var untouched));
        Assert.Null(untouched);
        Assert.Throws<InvalidOperationException>(() => plan.Prepare(input, Scope));
    }

    [Fact]
    public void EscapesCommentsAndUnrelatedKeysSurviveExactly()
    {
        string prefix = "\uFEFF/*关闭*/ {\r\n\"extensions.ignore\\u0052ecommendations\" : /* false */ ";
        string suffix = ",\r\n\"a\":-0.20e3,\"b\":\"false\",}\r\n";
        var input = Encoding.UTF8.GetBytes(prefix + "false" + suffix);
        var plan = RecommendationSetting.Preview(input, Scope);
        Assert.Equal(RecommendationOrigin.ExplicitFalse, plan.Origin);
        var (changed, receipt) = plan.Prepare(input, Scope);
        Assert.Equal(prefix + "true" + suffix, Encoding.UTF8.GetString(changed));
        Assert.Equal(SettingReturn.Changed, RecommendationSetting.Recover(changed, Scope, receipt, out var restored));
        Assert.Equal(input, restored);
    }

    [Fact]
    public void ExistingPreferenceDoesNotCreateManagement()
    {
        var input = Encoding.UTF8.GetBytes($"{{\"{Key}\":true}}");
        var plan = RecommendationSetting.Preview(input, Scope);
        Assert.Equal(RecommendationOrigin.AlreadyTrue, plan.Origin);
        Assert.Throws<InvalidOperationException>(() => plan.Prepare(input, Scope));
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{}{}")]
    [InlineData("{\"a\":0,\"A\":1}")]
    [InlineData("{\"extensions\":{}}")]
    [InlineData("{\"Extensions.ignoreRecommendations\":false}")]
    [InlineData("{\"extensions.ignoreRecommendations\":null}")]
    [InlineData("{\"extensions.ignoreRecommendations\":\"false\"}")]
    [InlineData("{\"extensions.ignoreRecommendations\":true,\"extensions.ignore\\u0052ecommendations\":false}")]
    [InlineData("{\"[demo]\":{\"extensions.ignoreRecommendations\":false}}")]
    [InlineData("{\"x\": [{\"extensions.ignoreRecommendations\":true}]}")]
    [InlineData("{\"nested\":[1,")]
    [InlineData("{/* missing end }")]
    public void UncertainInputIsRejected(string text) => Assert.Throws<InvalidDataException>(() =>
        RecommendationSetting.Preview(Encoding.UTF8.GetBytes(text), Scope));

    [Fact]
    public void RejectInvalidEncodingExcessSizeAndMissingScope()
    {
        Assert.Throws<InvalidDataException>(() => RecommendationSetting.Preview([123, 47, 47, 255, 10, 125], Scope));
        Assert.Throws<InvalidDataException>(() => RecommendationSetting.Preview("{}"u8, []));
        Assert.Throws<InvalidDataException>(() => RecommendationSetting.Preview(new byte[262145], Scope));
        var big = Encoding.UTF8.GetBytes("{" + new string(' ', 262142) + "}");
        var plan = RecommendationSetting.Preview(big, Scope);
        Assert.Throws<InvalidDataException>(() => plan.Prepare(big, Scope));
    }

    [Fact]
    public void RejectExternalEditsBeforeAndAfterAndConsumeFailedPreview()
    {
        var input = "{}"u8.ToArray();
        var plan = RecommendationSetting.Preview(input, Scope);
        Assert.Throws<InvalidOperationException>(() => plan.Prepare("{ }"u8, Scope));
        Assert.Throws<InvalidOperationException>(() => plan.Prepare(input, Scope));
        var other = new byte[32];
        Assert.Throws<InvalidOperationException>(() => RecommendationSetting.Preview(input, Scope).Prepare(input, other));
        var (changed, receipt) = RecommendationSetting.Preview(input, Scope).Prepare(input, Scope);
        Assert.Equal(SettingReturn.Conflict, RecommendationSetting.Recover(changed, other, receipt, out _));
        Assert.Equal(SettingReturn.Conflict, RecommendationSetting.Recover([.. changed, 32], Scope, receipt, out var refusal));
        Assert.Null(refusal);
        for (int i = 0; i < receipt.Length; i++)
        {
            var corrupted = receipt.ToArray();
            corrupted[i] ^= 1;
            foreach (var bytes in new[] { input, changed })
                Assert.Equal(SettingReturn.Conflict, RecommendationSetting.Recover(bytes, Scope, corrupted, out _));
        }
        for (int i = 0; i < receipt.Length; i++)
            Assert.Equal(SettingReturn.Conflict, RecommendationSetting.Recover(changed, Scope, receipt.AsSpan(0, i), out _));
    }
}

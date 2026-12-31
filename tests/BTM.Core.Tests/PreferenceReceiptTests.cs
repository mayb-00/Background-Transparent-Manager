using BTM.Core;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;

namespace BTM.Core.Tests;

public class PreferenceReceiptTests
{
    private static readonly PreferenceReceipt Sample = new("ldplayer", new string('A', 64), "confirm", "exit", true, Guid.NewGuid());

    [Theory]
    [InlineData("ldplayer", "confirm", "exit", true)]
    [InlineData("ldplayer", "exit", "confirm", false)]
    [InlineData("douyin", "tray", "exit", false)]
    [InlineData("douyin", "exit", "tray", true)]
    public void RoundTripAndInspect(string app, string original, string target, bool trial)
    {
        var receipt = new PreferenceReceipt(app, Convert.ToHexString(SHA256.HashData("test"u8)), original, target, trial, Guid.NewGuid());
        var raw = receipt.Encode();
        var decoded = PreferenceReceipt.Decode(raw);
        Assert.Equal(receipt, decoded);
        Assert.Equal(raw, decoded.Encode());
        Assert.Equal("original", decoded.Inspect(app, receipt.Binding, original));
        Assert.Equal("changed", decoded.Inspect(app, receipt.Binding, target));
        Assert.Equal("conflict", decoded.Inspect("other", receipt.Binding, target));
        Assert.Equal("conflict", decoded.Inspect(app, Sample.Binding, original));
        Assert.Equal("conflict", decoded.Inspect(app, receipt.Binding, target + " "));
    }

    private static byte[] WithChecksum(byte[] payload) => [.. payload, .. SHA256.HashData(payload)];

    [Fact]
    public void InvalidFieldsFailEvenWithCorrectChecksum()
    {
        var life = Sample with { App = "life-iqiyi", Original = "tray", Trial = false };
        PreferenceReceipt[] invalid = [
            life with { Trial = true }, life with { Trial = true, Original = "exit", Target = "tray" },
            life with { Target = "tray" }, life with { Original = "confirm" }, life with { App = "life-other" },
            Sample with { App = "LDPlayer" }, Sample with { App = "douyin" }, Sample with { Original = "tray" },
            Sample with { Original = "exit" }, Sample with { Target = "EXIT" }, Sample with { Target = null! },
            Sample with { Binding = new string('a', 64) }, Sample with { Binding = new string('G', 64) },
            Sample with { Binding = new string('0', 63) }, Sample with { Binding = Sample.Binding + "0" },
            Sample with { Binding = null! }, Sample with { Id = Guid.Empty }
        ];
        foreach (var item in invalid)
        {
            Assert.Equal("conflict", item.Inspect(item.App, item.Binding, item.Original));
            Assert.Throws<InvalidDataException>(() => item.Encode());
            var raw = WithChecksum(JsonSerializer.SerializeToUtf8Bytes(item));
            Assert.Throws<InvalidDataException>(() => PreferenceReceipt.Decode(raw));
        }
    }

    [Fact]
    public void RejectsDamageAndNoncanonicalEncodings()
    {
        var raw = Sample.Encode();
        byte[] payload = raw[..^SHA256.HashSizeInBytes];
        byte[][] invalid = [null!, [], new byte[513], raw[..^1], [.. raw, 0],
            WithChecksum([.. payload, 32]), WithChecksum([.. "{\"Trial\":true,"u8, .. payload[1..]])];
        foreach (var bytes in invalid)
            Assert.Throws<InvalidDataException>(() => PreferenceReceipt.Decode(bytes));
        for (int i = 0; i < raw.Length; i++)
        {
            var damaged = raw.ToArray();
            damaged[i] ^= 1;
            Assert.Throws<InvalidDataException>(() => PreferenceReceipt.Decode(damaged));
        }
    }
}

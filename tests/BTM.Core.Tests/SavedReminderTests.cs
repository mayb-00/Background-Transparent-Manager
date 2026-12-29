using BTM.Core;
using System.Text;
using Xunit;

namespace BTM.Core.Tests;

public class SavedReminderTests
{
    private static bool? Read(string text) => SavedReminder.Decode(Encoding.UTF8.GetBytes(text), "Alerts", "offers");

    [Theory]
    [InlineData("[Alerts]\r\noffers=1\r\n[Other]\r\nnormal=a=b", true)]
    [InlineData("[Alerts]\r\noffers=0", false)]
    public void ReadsOnlyExplicitBoolean(string text, bool expected) => Assert.Equal(expected, Read(text));

    [Theory]
    [InlineData("")]
    [InlineData("[Alerts]\r\nnormal=1")]
    [InlineData("[Other]\r\noffers=1")]
    [InlineData("[Alerts]\r\noffers=1\r\n[Other]\r\nOFFERS=0")]
    [InlineData("[Alerts]\r\noffers=1\r\noffers=1")]
    [InlineData("[Alerts]\r\noffers=1\r\n[alerts]")]
    [InlineData("[Alerts]\r\nOffers=1")]
    [InlineData("[Alerts]\r\noffers=01")]
    [InlineData("[Alerts]\r\noffers=\"1\"")]
    [InlineData("[Alerts]\r\noffers=1\0")]
    [InlineData("[Alerts]\noffers=1")]
    [InlineData("\uFEFF[Alerts]\r\noffers=1")]
    [InlineData("[Alerts]\r\noffers=0\r\n offers=1")]
    public void AmbiguousOrMissingIsUnknown(string text) => Assert.Null(Read(text));

    [Fact]
    public void InvalidEncodingAndOverflowFailClosed()
    {
        Assert.Null(SavedReminder.Decode([.. "[Alerts]\r\noffers=1\r\nx="u8, 255], "Alerts", "offers"));
        Assert.Null(Read("[Alerts]\r\noffers=1\r\nx=" + new string('a', SavedReminder.MaxBytes)));
    }
}

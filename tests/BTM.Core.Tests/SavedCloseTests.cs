using BTM.Core;
using System.Text;
using Xunit;

namespace BTM.Core.Tests;

public class SavedCloseTests
{
    [Theory]
    [InlineData("{\"mode\":0}", CloseMode.Confirm)]
    [InlineData("{\"other\":{\"mode\":0},\"mode\":1}", CloseMode.Direct)]
    [InlineData("{\"mode\":1,\"m\\u006fde\":1}", CloseMode.Unknown)]
    [InlineData("{\"mode\":0,\"Mode\":1}", CloseMode.Unknown)]
    [InlineData("{\"other\":{\"mode\":0}}", CloseMode.Unknown)]
    [InlineData("{\"MODE\":1}", CloseMode.Unknown)]
    [InlineData("{\"mode\":0}{}", CloseMode.Unknown)]
    [InlineData("[]", CloseMode.Unknown)]
    public void ExactRootKey(string json, CloseMode expected) =>
        Assert.Equal(expected, SavedClose.Decode(Encoding.UTF8.GetBytes(json), "mode", 0, 1));

    [Fact]
    public void NeverCoercesOrGuesses()
    {
        foreach (string value in new[] { "-0", "1.0", "1e0", "2", "true", "null", "01", "\"0\"", "2147483648" })
            ExactRootKey("{\"mode\":" + value + "}", CloseMode.Unknown);
        Assert.Equal(CloseMode.Unknown, SavedClose.Decode("{\"x\":1}"u8.ToArray(), "x", 1, 1));
        Assert.Equal(CloseMode.Direct, SavedClose.Decode("{\"x\":0}"u8.ToArray(), "x", 1, 0));
        ExactRootKey("{\"mode\":0}".PadRight(SavedClose.MaxBytes + 1), CloseMode.Unknown);
    }
}

using System.Text;
using System.Text.Json;
using BTM.Core;
using BTM.DownloadBridge;
using Xunit;

public class BridgeSessionTests
{
    [Fact]
    public void TemporaryWorkerEntryIsExactAndExpires()
    {
        var start = DateTimeOffset.UnixEpoch;
        var id = new string('b', 32);
        var origin = $"chrome-extension://{id}/";
        const string parent = "--parent-window=0";
        bool Check(string[] args, double seconds = 0) => NativeEntry.Allows(args, id, start.AddSeconds(seconds), start);
        Assert.True(Check([origin, parent], 119.9));
        Assert.False(Check([origin, parent], 120));
        Assert.False(Check([origin, parent], -1));
        Assert.False(Check([origin]));
        Assert.False(Check([origin, parent, "--lab"]));
        Assert.False(Check([origin.ToUpperInvariant(), parent]));
        Assert.False(Check([origin + "page", parent]));
        Assert.False(Check([origin, "--parent-window=1"]));
        Assert.False(Check([origin.Replace('b', 'c'), parent]));
        Assert.False(NativeEntry.Allows(["chrome-extension:///", parent], "", start, start));
    }

    private static byte[] Frame(string? reply, bool open, string states) =>
        JsonSerializer.SerializeToUtf8Bytes(new { v = 1, reply, open, states });
    private static BridgeSession.Summary Send(BridgeSession s, double at, string states, bool open = false) =>
        s.Accept(Frame(s.Ticket, open, states), TimeSpan.FromSeconds(at));

    [Fact]
    public void RealisticTransitionsAndReopen()
    {
        var s = new BridgeSession();
        Assert.Equal(DownloadFinding.WindowPresent, Send(s, 0, "A", true).Finding);
        Assert.Equal(DownloadFinding.Paused, Send(s, 1, "PA").Finding);
        Assert.Equal(new BridgeSession.Summary(DownloadFinding.Paused, 2, 1, 1, 0), Send(s, 2, "PD"));
        Assert.Equal(DownloadFinding.Receiving, Send(s, 3, "AD").Finding);
        Assert.Equal(DownloadFinding.Settling, Send(s, 4, "DD").Finding);
        Assert.Equal(DownloadFinding.Settling, Send(s, 6, "DD").Finding);
        Assert.Equal(DownloadFinding.TrackedDownloadsComplete, Send(s, 9, "DD").Finding);
        Assert.Equal(DownloadFinding.Receiving, Send(s, 10, "DDA").Finding);
        Assert.Equal(new BridgeSession.Summary(DownloadFinding.NeedsAttention, 3, 0, 2, 1), Send(s, 11, "DDX"));
        Assert.Equal(DownloadFinding.Returned, Send(s, 12, "DDX", true).Finding);
    }
    [Fact]
    public void ReplayAndCrossSessionFailPermanently()
    {
        var s = new BridgeSession();
        var first = Frame(s.Ticket, true, "A");
        s.Accept(first, TimeSpan.Zero);
        foreach (var receiver in new[] { s, new BridgeSession() })
        {
            Assert.Throws<InvalidDataException>(() => receiver.Accept(first, TimeSpan.FromSeconds(1)));
            Assert.Null(receiver.Ticket);
            Assert.Throws<InvalidDataException>(() => Send(receiver, 2, "D"));
        }
    }
    [Theory]
    [InlineData("\"v\":1,")]
    [InlineData("\"url\":\"never\",")]
    [InlineData("\"id\":1,")]
    [InlineData("\"file\":\"unwanted\",")]
    [InlineData("\"command\":\"run\",")]
    [InlineData("\"\\u0076\":1,")]
    public void ExtraAndDuplicateFieldsFail(string extra)
    {
        var s = new BridgeSession();
        var raw = Encoding.UTF8.GetString(Frame(s.Ticket, false, "")).Insert(1, extra);
        Assert.Throws<InvalidDataException>(() => s.Accept(Encoding.UTF8.GetBytes(raw), TimeSpan.Zero));
        Assert.Null(s.Ticket);
    }
    [Fact]
    public void BrokenOrLateStreamsCannotClaimCompletion()
    {
        foreach (string next in new[] { "", "A", "?", new string('D', 129) })
        {
            var s = new BridgeSession();
            Send(s, 0, "D", true);
            Assert.Throws<InvalidDataException>(() => Send(s, 1, next));
            Assert.Null(s.Ticket);
        }
        foreach (double time in new[] { 0, 0.5, 4.001 })
        {
            var s = new BridgeSession(); Send(s, 1, "A", true);
            Assert.Throws<InvalidDataException>(() => Send(s, time, "D"));
            Assert.Null(s.Ticket);
        }
    }
    [Fact]
    public void BothBudgetsAreBounded()
    {
        var s = new BridgeSession();
        for (int i = 0; i < 1800; i++) Send(s, i * 0.25, "A", true);
        Assert.Null(s.Ticket);
        s = new BridgeSession();
        for (int i = 0; i < 600; i++) Send(s, i * 3, "A", true);
        Assert.Throws<InvalidDataException>(() => Send(s, 1800, "D"));
        Assert.Null(s.Ticket);
    }
    [Fact]
    public void FramingRejectsTruncationAndInvalidLengthBeforeReadingBody()
    {
        foreach (int length in new[] { -1, 0, 513, int.MaxValue })
            Assert.Throws<InvalidDataException>(() => BridgeSession.Receive(new MemoryStream(BitConverter.GetBytes(length))));
        Assert.Throws<EndOfStreamException>(() => BridgeSession.Receive(new MemoryStream([3, 0, 0, 0, 1])));
        Assert.Throws<EndOfStreamException>(() => BridgeSession.Receive(new MemoryStream([4, 0])));
        using var stream = new MemoryStream();
        BridgeSession.Send(stream, new { v = 1 }); stream.Position = 0;
        Assert.Equal("{\"v\":1}", Encoding.UTF8.GetString(BridgeSession.Receive(stream)));
    }
}

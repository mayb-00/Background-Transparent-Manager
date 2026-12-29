using System.Text;
using BTM.Core;
using Xunit;

public class ComponentRhythmTests
{
    private const string Marker = "Sample::entry";
    private static byte[] Entry(string time) => Encoding.ASCII.GetBytes($"{time}\t32\t{Marker}\t(124):start ignored\r\n");
    private static readonly byte[] First = Entry("03-01\t23:30:00.000");
    private static readonly byte[] Second = Entry("03-02\t00:00:02.000");

    [Fact]
    public void RequiresThreeConsecutiveIntervalsIncludingEmptyPeriods()
    {
        byte[] rows = [.. First, .. Second, .. "unrelated\n"u8, .. Entry("03-02\t00:30:00.000")];
        Assert.False(ComponentRhythm.Measure(rows, Marker)!.Regular);
        var good = ComponentRhythm.Measure([.. rows, .. Entry("03-02\t01:00:00.001")], Marker)!;
        Assert.True(good.Regular);
        Assert.Equal(3, good.NearHalfHour);
        Assert.False(good.ActionAuthorized || good.DisplayVerified);
        foreach (string at in new[] { "03-02\t01:00:02.001", "03-02\t01:30:00.000" })
        {
            var gap = ComponentRhythm.Measure([.. rows, .. Entry(at)], Marker)!;
            Assert.False(gap.Regular);
            Assert.Equal(3, gap.Intervals);
            Assert.Equal(2, gap.NearHalfHour);
        }
    }

    [Fact]
    public void CountsOnlySingleChecksWithinAnEntryBlock()
    {
        const string probe = "Example::check";
        byte[] skip = "03-01\t23:30:01.000\t42\tExample::check\t(6):decision not show\n"u8.ToArray();
        byte[] other = "03-02\t00:00:04.000\t42\tExample::check\t(6):other\n"u8.ToArray();
        Assert.Null(ComponentRhythm.Measure([.. First, .. skip, .. Second], Marker)!.SingleSkipBlocks);
        Assert.Equal(1, ComponentRhythm.Measure([.. skip, .. First, .. skip, .. Second, .. other], Marker, probe)!.SingleSkipBlocks);
        var mixed = ComponentRhythm.Measure([.. First, .. skip, .. skip, .. Second, .. "unrelated not show\n"u8], Marker, probe)!;
        Assert.Equal(0, mixed.SingleSkipBlocks);
        Assert.False(mixed.DisplayVerified || mixed.ActionAuthorized);
        Assert.Null(ComponentRhythm.Measure([.. First, .. "bad Example::check\t(1):not show\n"u8, .. Second], Marker, probe));
        Assert.Null(ComponentRhythm.Measure([.. First, .. Second], Marker, Marker));
    }

    [Fact]
    public void RejectsUnknownClockOrderingAndMalformedRecords()
    {
        foreach (byte[] bad in new byte[][] { [], First, [.. First, .. First], [.. Second, .. First],
            [.. First, .. Second, 0, 10], [.. First, .. Second, 65], [.. First, .. Entry("02-31\t22:00:00.000")],
            [.. First, .. Second, .. "bad Sample::entry\t(1):start x\n"u8], new byte[ComponentRhythm.MaxBytes + 1] })
            Assert.Null(ComponentRhythm.Measure(bad, Marker));
        Assert.Null(ComponentRhythm.Measure([.. First, .. Second], "Sample::*"));
    }
}

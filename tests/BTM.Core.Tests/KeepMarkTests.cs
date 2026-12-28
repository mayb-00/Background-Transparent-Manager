using BTM.Core;
using Xunit;

public class KeepMarkTests
{
    private static readonly string Stamp = new('1', 64), Other = new('2', 64);

    [Fact]
    public void AReleaseCannotReviveOldConfirmations()
    {
        var off = KeepMark.Read(null, Stamp, true);
        Assert.True(off.StillUnblocked(KeepMark.Read(null, Stamp, true)));
        Assert.False(off.StillUnblocked(null));
        var keep = KeepMark.Read(off.Next(Stamp), Stamp, true);
        Assert.True(keep.Blocked);
        Assert.False(keep.StillUnblocked(keep));
        var released = KeepMark.Read(keep.Next(Stamp), Stamp, true);
        Assert.True(released.StillUnblocked(released));
        Assert.False(released.StillUnblocked(off));
        Assert.False(released.ActionAuthorized);
        var changed = KeepMark.Read(released.Value, Other, true);
        Assert.True(changed.Blocked && changed.ChangedVersion);
        Assert.False(KeepMark.Read(changed.Next(Other), Other, true).Blocked);
    }

    [Fact]
    public void IncompleteOrMalformedValuesProtectWithoutAllowingOverwrite()
    {
        foreach (var value in new string?[] { null, "", "release", $"1:release:{Stamp}:{Guid.Empty:N}",
                 $"1:release:{Stamp}:{Guid.NewGuid():N}:extra", $"1:keep:{Stamp}:{Guid.NewGuid():N}\0" })
        {
            var mark = KeepMark.Read(value, Stamp, value != null);
            Assert.True(mark.Blocked);
            Assert.False(mark.Readable);
            Assert.Throws<InvalidOperationException>(() => mark.Next(Stamp));
        }
    }
}

using BTM.Core;
using Xunit;

namespace BTM.Core.Tests;

public class ExitSettlementTests
{
    private static readonly ExitChoice Off = ExitChoice.Read(null, new string('A', 64));
    private static readonly ExitChoice On = Off.Change(ExitMode.Enabled, true);
    private static readonly DeskPin A = new(3, 11, "guard", 0, Parent: 1);
    private static readonly DeskPin B = new(4, 12, "widget", 20, 21, 1);

    [Fact]
    public void UsesReviewedOrderAndOriginalDeadlineAcrossConfirmations()
    {
        DeskPin[] pins = [B, A];
        var settlement = new ExitSettlement(On, pins, 100);
        pins[0] = A;
        Assert.False(settlement.ActionAuthorized);
        var same = ExitChoice.Read(On.Encode(), On.Binding);
        Assert.Equal(B, settlement.Next(same, [A, B with { }], 100));
        settlement.Confirm(B with { }, true);
        Assert.Equal(A, settlement.Next(On, [A], 15099));
        settlement.Confirm(A, true);
        Assert.Null(settlement.Next(On, [], 15099));
        Assert.Throws<InvalidDataException>(() => settlement.Next(On, [], 15099));
    }

    [Fact]
    public void EmptyReviewStillRequiresAnExactSnapshot()
    {
        Assert.Null(new ExitSettlement(On, [], long.MaxValue).Next(On, [], long.MaxValue));
        var empty = new ExitSettlement(On, [], 0);
        Assert.Throws<InvalidDataException>(() => empty.Next(On, [A], 0));
        Assert.Throws<InvalidDataException>(() => empty.Next(On, [], 0));
    }

    [Fact]
    public void RejectsInvalidReviews()
    {
        static void Reject(params DeskPin[] pins) => Assert.Throws<InvalidDataException>(() => new ExitSettlement(On, pins, 0));
        Reject(null!);
        Reject(A, null!);
        Reject(A, B, A with { Id = 5, File = "extra" });
        Reject(A, B with { File = "GUARD" });
        Reject(A, B with { Id = A.Id });
        Reject(A, B with { Parent = 2 });
        Reject(A with { Parent = 0 });
        Reject(A with { Parent = A.Id });
        Reject(A with { Id = 0 });
        Reject(A with { Created = 0 });
        Reject(A with { File = " " });
        Reject(B with { WindowThread = 0 });
        Assert.Throws<InvalidDataException>(() => new ExitSettlement(On, [], -1));
        Assert.Throws<InvalidDataException>(() => new ExitSettlement(Off, [], 0));
        Assert.Throws<InvalidDataException>(() => new ExitSettlement(On.Change(ExitMode.Paused, false), [A], 0));
    }

    [Fact]
    public void MissingDuplicateExtraOrChangedPinsPermanentlyInvalidate()
    {
        static void Reject(params DeskPin[] observed)
        {
            var s = new ExitSettlement(On, [A, B], 0);
            Assert.Throws<InvalidDataException>(() => s.Next(On, observed, 0));
            Assert.Throws<InvalidDataException>(() => s.Next(On, [A, B], 1));
        }
        Reject(null!);
        Reject(A, null!);
        Reject(A);
        Reject(A, A);
        Reject(A, B, A);
        Reject(A, B with { Created = 13 });
        Reject(A, B with { WindowThread = 22 });
        Reject(A, B with { Parent = 2 });
        Reject(A, B with { File = "Widget" });
    }

    [Fact]
    public void RechecksChoiceTimeAndSurvivorsAfterEachExit()
    {
        static void Reject(ExitChoice choice, long now, params DeskPin[] observed)
        {
            var s = new ExitSettlement(On, [A, B], 100);
            Assert.Equal(A, s.Next(On, [A, B], 500));
            s.Confirm(A, true);
            Assert.Throws<InvalidDataException>(() => s.Next(choice, observed, now));
            Assert.Throws<InvalidDataException>(() => s.Next(On, [B], 501));
        }
        var paused = On.Change(ExitMode.Paused, false);
        Reject(paused, 500, B);
        Reject(paused.Change(ExitMode.Enabled, false), 500, B);
        Reject(On.Change(ExitMode.Off, false), 500, B);
        Reject(On, 499, B);
        Reject(On, 15100, B);
        Reject(On, 500, A, B);
        Reject(On, 500, A with { Created = 14 });
        Reject(On, 500);
    }

    [Fact]
    public void PendingClaimCannotBeReissuedOrRecoveredAfterAnError()
    {
        static void Reject(Action<ExitSettlement> error)
        {
            var s = new ExitSettlement(On, [A, B], 0);
            Assert.Equal(A, s.Next(On, [A, B], 0));
            Assert.Throws<InvalidDataException>(() => error(s));
            Assert.Throws<InvalidDataException>(() => s.Confirm(A, true));
            Assert.Throws<InvalidDataException>(() => s.Next(On, [B], 1));
        }
        Reject(s => s.Next(On, [A, B], 0));
        Reject(s => s.Confirm(A, false));
        Reject(s => s.Confirm(B, true));
        Reject(s => s.Confirm(A with { Created = 14 }, true));
        Reject(s => { s.Confirm(A, true); s.Confirm(A, true); });
        var fresh = new ExitSettlement(On, [A], 0);
        Assert.Throws<InvalidDataException>(() => fresh.Confirm(A, true));
        Assert.Throws<InvalidDataException>(() => fresh.Next(On, [A], 0));
    }
}

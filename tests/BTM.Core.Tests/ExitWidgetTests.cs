using BTM.Core;
using Xunit;

namespace BTM.Core.Tests;

public class ExitWidgetTests
{
    private static readonly ExitChoice On = ExitChoice.Read(null, new string('A', 64)).Change(ExitMode.Enabled, true);
    private static readonly DeskPin Main = new(1, 10, "entry", 100, 101);
    private static readonly DeskPin Tray = new(2, 11, "tray", 0, Parent: 1);
    private static readonly DeskPin Guard = new(3, 11, "guard", 0, Parent: 1);
    private static readonly DeskPin Widget = new(4, 12, "widget", 200, 201, 2);

    private static ExitGroup Attach(params DeskPin[] pins) =>
        ExitGroup.AttachWidget(pins, pins.Reverse().ToArray(), "entry", "tray", "guard", "widget");

    [Fact]
    public void MixedParentsRequireOptInAtBothStages()
    {
        DeskPin[] pins = [Main, Tray, Guard, Widget];
        Assert.Throws<InvalidDataException>(() => ExitGroup.Attach(pins, pins, "entry", "tray", "guard", "widget"));
        var group = Attach(pins);
        var result = group.ObserveDeparture(0, 5000, [Widget, Guard], [Guard, Widget], 5000);
        Assert.Throws<InvalidDataException>(() => new ExitSettlement(On, result, 0));
        Array.Reverse(result);
        var settlement = new ExitSettlement(On, result, 0, group);
        result[0] = Tray;
        Assert.False(settlement.ActionAuthorized);
        Assert.Equal(Guard, settlement.Next(On, [Widget, Guard], 0));
        settlement.Confirm(Guard, true);
        Assert.Equal(Widget, settlement.Next(On, [Widget], 1));
        settlement.Confirm(Widget, true);
        Assert.Null(settlement.Next(On, [], 2));
    }

    [Fact]
    public void RejectsConflictingOrMissingLinksAndNonStrictTimes()
    {
        static void Reject(params DeskPin[] pins) => Assert.Throws<InvalidDataException>(() => Attach(pins));
        Reject(Main, Widget);
        Reject(Main, Tray, Tray with { Id = 5 }, Widget);
        Reject(Main, Tray, Tray with { Id = 5, Parent = 6 }, Widget);
        Reject(Main, Tray with { Parent = 5 }, Widget);
        Reject(Main, Tray, Widget with { Parent = 5 });
        Reject(Main, Tray with { Created = Main.Created }, Widget);
        Reject(Main, Tray, Widget with { Created = Tray.Created });
        Reject(Main, Tray with { Created = 13 }, Widget);
        Reject(Main, Tray, Guard with { Parent = Tray.Id }, Widget);
        Reject(Main, Tray, Widget, Widget with { Id = 5, Parent = Main.Id });
        Reject(Main, Tray, Widget with { WindowThread = Main.WindowThread });
        var group = Attach(Main, Tray, Widget);
        Assert.Throws<InvalidDataException>(() => group.ObserveDeparture(0, 5000, [Tray], [Tray], 5000));
        Assert.Throws<InvalidDataException>(() => new ExitSettlement(On, [], 0, group));
    }

    [Fact]
    public void RequiresSuccessfulExactDepartureEvenForDirectChildrenOrEmptySets()
    {
        var direct = Widget with { Parent = Main.Id };
        var group = Attach(Main, Guard, direct);
        Assert.Throws<InvalidDataException>(() => new ExitSettlement(On, [], 0, group));
        Assert.Throws<InvalidDataException>(() => new ExitSettlement(On, [Guard], 0, null!));
        DeskPin[] remaining = [Guard];
        var result = group.ObserveDeparture(0, 5000, remaining, remaining, 5000);
        remaining[0] = direct;
        result[0] = Guard with { Created = 15 };
        Assert.Throws<InvalidDataException>(() => new ExitSettlement(On, result, 0, group));
        Assert.Throws<InvalidDataException>(() => new ExitSettlement(On, remaining, 0, group));
        Assert.Throws<InvalidDataException>(() => new ExitSettlement(On, [Guard, direct], 0, group));
        Assert.Throws<InvalidDataException>(() => new ExitSettlement(On, [], 0, group));
        Assert.Throws<InvalidDataException>(() => new ExitSettlement(On, [Guard], 0, group));
        var once = Attach(Main, Guard);
        once.ObserveDeparture(0, 5000, [Guard], [Guard], 5000);
        var single = new ExitSettlement(On, [Guard], 0, once);
        Assert.Throws<InvalidDataException>(() => single.Next(On, [Guard], 15000));
        Assert.Throws<InvalidDataException>(() => new ExitSettlement(On, [Guard], 15001, once));
        var empty = Attach(Main, Guard);
        empty.ObserveDeparture(0, 5000, [], [], 5000);
        Assert.Null(new ExitSettlement(On, [], 0, empty).Next(On, [], 0));
    }

    [Fact]
    public void RejectsForgedMixedParentReviews()
    {
        void Reject(params DeskPin[] pins)
        {
            var group = Attach(Main, Tray, Guard, Widget);
            group.ObserveDeparture(0, 5000, [Guard, Widget], [Widget, Guard], 5000);
            Assert.Throws<InvalidDataException>(() => new ExitSettlement(On, pins, 0, group));
        }
        Reject(Guard);
        Reject(Guard, Guard);
        Reject(Guard, Widget with { Parent = Main.Id });
        Reject(Guard, Widget with { Parent = 99 });
        Reject(Guard, Widget with { WindowThread = 202 });
        Reject(Guard, Tray);
    }
}

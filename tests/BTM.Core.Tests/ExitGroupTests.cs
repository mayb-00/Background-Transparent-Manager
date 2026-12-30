using BTM.Core;
using Xunit;

namespace BTM.Core.Tests;

public class ExitGroupTests
{
    private static readonly DeskPin Main = new(1, 11, "entry", 100, 101);
    private static readonly DeskPin Tray = new(2, 11, "tray", 0);
    private static readonly DeskPin Guard = new(3, 12, "guard", 0, Parent: 1);
    private static readonly DeskPin Widget = new(4, 13, "widget", 200, 201, 1);

    private static ExitGroup Create(DeskPin[] first, DeskPin[] second) =>
        new([], first, second, "entry", "tray", "guard", "widget", 10);

    private static ExitGroup Group() => Create([Main, Tray, Guard, Widget], [Widget, Guard, Tray, Main]);

    [Fact]
    public void AcceptsOnlyOriginalChildrenInAnyOrderAndConsumesSuccess()
    {
        DeskPin[] original = [Main, Tray, Guard, Widget];
        var group = Create(original, [Widget, Tray, Guard, Main]);
        original[2] = Tray;
        Assert.Equal(Main, group.Main);
        DeskPin[] remaining = [Widget, Guard];
        var result = group.Review(Main with { }, 0, 29999, remaining, [Guard, Widget], 5000, false);
        remaining[0] = Tray;
        Assert.Equal(2, result.Length);
        Assert.Contains(Widget, result);
        Assert.Contains(Guard, result);
        Assert.Throws<InvalidDataException>(() => group.Review(Main, 0, 5000, [], [], 5000, false));
        foreach (var child in new[] { Guard, Widget, Widget with { Window = 0, WindowThread = 0 } })
            Assert.Equal(child, Assert.Single(Create([Main, child], [child, Main])
                .Review(Main, 0, 5000, [child], [child], 5000, false)));
    }

    [Fact]
    public void EnforcesBaselineSizeAndExactSnapshotEquality()
    {
        DeskPin[] pair = [Main, Tray];
        Assert.Throws<InvalidDataException>(() => new ExitGroup([Tray], pair, pair, "entry", "tray", "guard", "widget", 10));
        Assert.Throws<InvalidDataException>(() => new ExitGroup([], pair, pair, "entry", "tray", "guard", "GUARD", 10));
        Assert.Throws<InvalidDataException>(() => Create(pair, [Main, Tray with { Parent = 1 }]));
        Assert.Throws<InvalidDataException>(() => Create(pair, [Main, Main]));
        Assert.Throws<InvalidDataException>(() => Create(pair, [Main, Tray, Tray]));
        Assert.Throws<InvalidDataException>(() => Create([Main], [Main]));
        DeskPin[] full = [Main, .. Enumerable.Range(2, 59).Select(id => Tray with { Id = id })];
        Assert.Empty(Create(full, full).Review(Main, 0, 5000, [], [], 5000, false));
        DeskPin[] excess = [.. full, Tray with { Id = 61 }];
        Assert.Throws<InvalidDataException>(() => Create(excess, excess));
    }

    [Fact]
    public void RejectsInvalidIdentitiesWindowsAndLineageEvenWhenRepeated()
    {
        static void Reject(params DeskPin[] pins) => Assert.Throws<InvalidDataException>(() => Create(pins, pins));
        Reject(Main, null!);
        Reject(Main, Tray with { Id = 0 });
        Reject(Main, Tray with { Id = Main.Id });
        Reject(Main, Tray with { Created = 10 });
        Reject(Main, Tray with { File = "other" });
        Reject(Main, Main with { Id = 5, Window = 300, WindowThread = 301 });
        Reject(Main with { Window = 0, WindowThread = 0 }, Widget);
        Reject(Main with { WindowThread = 0 }, Tray);
        Reject(Main, Tray with { Window = 3, WindowThread = 4 });
        Reject(Main, Guard with { Window = 3, WindowThread = 4 });
        Reject(Main, Widget with { Window = 0 });
        foreach (var child in new[] { Guard, Widget })
        {
            Reject(Main, child with { Created = Main.Created });
            Reject(Main, child with { Parent = Tray.Id }, Tray);
            Reject(Main, child, child with { Id = 5, Window = 0, WindowThread = 0 });
        }
    }

    [Theory]
    [InlineData(1, 5000, 5000, false)]
    [InlineData(0, -1, 5000, false)]
    [InlineData(0, 30000, 5000, false)]
    [InlineData(0, 5000, 4999, false)]
    [InlineData(0, 5000, 5001, false)]
    [InlineData(0, 5000, 5000, true)]
    public void FailedReviewCannotBeRetried(int code, long elapsed, long stable, bool revoked)
    {
        var group = Group();
        Assert.Throws<InvalidDataException>(() => group.Review(Main, code, elapsed, [], [], stable, revoked));
        Assert.Throws<InvalidDataException>(() => group.Review(Main, 0, 5000, [], [], 5000, false));
    }

    [Fact]
    public void RejectsWrongCloseTargetAndChangedOrDuplicatedSurvivors()
    {
        static void Reject(DeskPin posted, DeskPin[] first, DeskPin[] second) =>
            Assert.Throws<InvalidDataException>(() => Group().Review(posted, 0, 5000, first, second, 5000, false));
        Reject(Main with { WindowThread = 9 }, [], []);
        Reject(Widget, [], []);
        Reject(Main, [Guard], []);
        Reject(Main, [Guard], [Widget]);
        Reject(Main, [Guard, Guard], [Guard, Guard]);
        Reject(Main, [Guard, Widget], [Widget, Widget]);
        Reject(Main, [], null!);
        foreach (var pin in new[] { Main, Tray, Guard with { Created = 20 }, Widget with { Window = 99 } })
            Reject(Main, [pin], [pin]);
    }
}

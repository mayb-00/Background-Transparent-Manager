using BTM.Core;
using Xunit;

namespace BTM.Core.Tests;

public class DepartureWitnessTests
{
    private static readonly OfflineProfile Profile = new("player", "Player", "Player", "1", "1", "guide", "", "guard.exe",
        [new("main.exe", "publisher", "main"), new("guard.exe", "publisher", "guard")], "map", "study", "1");
    private static readonly DeskPin Main = new(1, 10, "main.exe", 100, 42);
    private static readonly DeskPin Hidden = Main with { Window = 0, WindowThread = 0 };
    private static readonly DeskPin Guard = new(2, 12, "guard.exe", 0);
    private static DepartureWitness Start() => new(Profile, [Guard, Main], 1);

    [Fact] public void TrayOrReopenNeverProvesExit()
    {
        var w = Start();
        Assert.Equal(DepartureStage.Visible, w.Observe(0, [Main, Guard], null));
        Assert.Equal(DepartureStage.Hidden, w.Observe(15, [Hidden, Guard], null));
        Assert.Equal(DepartureStage.Hidden, w.Observe(15000, [Hidden, Guard], null));
        Assert.Equal(DepartureStage.Retain, w.Observe(15100, [Main, Guard], null));
        Assert.Equal(DepartureStage.Retain, w.Observe(16000, [Guard], 0));
    }

    [Fact] public void StableChildIsOnlyAHint()
    {
        var w = Start();
        Assert.Equal(DepartureStage.Verifying, w.Observe(100, [Guard], 0));
        Assert.Equal(DepartureStage.Verifying, w.Observe(5099, [Guard], 0));
        Assert.Equal(DepartureStage.Candidate, w.Observe(5100, [Guard], 0));
        Assert.False(w.ActionAuthorized);
        Assert.Equal(DepartureStage.Retain, w.Observe(5101, [Guard], 0));
        w = Start();
        w.Observe(100, [Guard], 0);
        Assert.Equal(DepartureStage.Verifying, w.Observe(5100, [], 0));
        Assert.Equal(DepartureStage.Empty, w.Observe(10100, [], 0));
    }

    [Fact] public void WrongLineageExitOrSampleRetains()
    {
        Assert.Throws<InvalidDataException>(() => new DepartureWitness(Profile, [Main, Guard], 3));
        Assert.Throws<InvalidDataException>(() => new DepartureWitness(Profile, [Main, Guard with { Created = 9 }], 1));
        Assert.Equal(DepartureStage.Expired, Start().Observe(90000, [Guard], 0));
        Assert.Equal(DepartureStage.Retain, Start().Observe(0, [Guard], null));
        Assert.Equal(DepartureStage.Retain, Start().Observe(0, [Main, Guard], 0));
        Assert.Equal(DepartureStage.Retain, Start().Observe(0, [Guard], -1));
        foreach (DeskPin[]? sample in new DeskPin[]?[] { null, [Guard with { Created = 13 }], [Guard, Guard],
            [Main, Guard], [Guard with { Window = 10, WindowThread = 3 }], [Guard with { Id = 5 }] })
        {
            var w = Start();
            w.Observe(10, [Guard], 0);
            Assert.Equal(DepartureStage.Retain, w.Observe(5010, sample, 0));
        }
    }
}

using BTM.Core;
using Xunit;

namespace BTM.Core.Tests;

public class DeskReviewTests
{
    private static readonly DeskPin Main = new(8, 20, "paper.exe", 12, 3, 1);
    private static readonly DeskPin Helper = new(9, 30, "helper.exe", 0, 0, 8);

    [Fact] public void IncompleteIsNeverProofOfExit()
    {
        foreach (var sample in new DeskPin[]?[] { null, [Main, Main], [Main with { Id = 0 }],
            [Main with { Created = 0 }], [Main with { File = "" }], [null!] })
        {
            Assert.Equal(DeskOutcome.Incomplete, DeskReview.Compare(sample, [], [], 5000));
            Assert.Equal(DeskOutcome.Incomplete, DeskReview.Compare([Main], sample, [], 5000));
            Assert.Equal(DeskOutcome.Incomplete, DeskReview.Compare([Main], [], sample, 5000));
        }
        Assert.Equal(DeskOutcome.Incomplete, DeskReview.Compare([], [], [], 4999));
        Assert.Equal(DeskOutcome.TwiceEmpty, DeskReview.Compare([], [], [], 5000));
    }

    [Fact] public void ReappearanceAndBriefReplacementBothInvalidateZero()
    {
        foreach (var replacement in new[] { Main with { Created = 21 }, Main with { File = "other.exe" },
            Main with { Parent = 3 }, Main with { Id = 80 } })
        {
            Assert.Equal(DeskOutcome.Changed, DeskReview.Compare([Main], [replacement], [], 5200));
            Assert.Equal(DeskOutcome.Changed, DeskReview.Compare([Main], [Main], [replacement], 5200));
        }
        Assert.Equal(DeskOutcome.Changed, DeskReview.Compare([Main, Helper], [Helper], [Main, Helper], 5200));
        Assert.Equal(DeskOutcome.Changed, DeskReview.Compare([], [Main], [], 5200));
    }

    [Fact] public void HidingDoesNotMeanExitAndOrderDoesNotMatter()
    {
        var hidden = Main with { Window = 0, WindowThread = 0 };
        Assert.Equal(DeskOutcome.Remaining, DeskReview.Compare([Main, Helper], [Helper, hidden], [hidden], 5200));
        Assert.Equal(DeskOutcome.LateExit, DeskReview.Compare([Main, Helper], [Helper], [], 5200));
        Assert.Equal(DeskOutcome.TwiceEmpty, DeskReview.Compare([Main, Helper], [], [], 5200));
    }
}

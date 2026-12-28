using BTM.Core;
using Xunit;

namespace BTM.Core.Tests;

public class UploadStudyTests
{
    private static UploadFrame[] Frames() => new[] { (201, "match"), (503, "none"), (201, "mismatch"), (202, "none") }
        .SelectMany((pair, i) =>
        {
            var first = new UploadFrame(i, 25, true, 1048576, 1048576, false, 0, "none");
            return new[] { first, first with { Ms = 1225 }, first with { Ms = 1230, Done = true, Status = pair.Item1, Receipt = pair.Item2 } };
        }).ToArray();

    [Fact] public void IdenticalCompletedBodiesDoNotProveCommitOrApplicationIdle()
    {
        var frames = Frames();
        var result = UploadStudy.Review(frames);
        Assert.Equal("contrast", result.State);
        Assert.Equal(new[] { "acknowledged", "unavailable", "conflict", "accepted-pending" }, result.Findings.Select(r => r.Outcome));
        Assert.All(result.Findings, r => Assert.Equal(1200, r.PendingMs));
        Assert.False(result.IdleConfirmed);
        Assert.False(result.ActionAuthorized);
        frames[8] = frames[8] with { Receipt = "match" };
        Assert.Equal("incomplete-contrast", UploadStudy.Review(frames).State);
    }

    [Fact] public void InconsistentEvidenceIsNotAContrast()
    {
        var frames = Frames();
        Assert.Throws<InvalidDataException>(() => UploadStudy.Review(null!));
        Assert.Throws<InvalidDataException>(() => UploadStudy.Review(frames[..^1]));
        foreach (var replacement in new UploadFrame[] { null!, frames[0], frames[1] with { Ms = 1224 },
            frames[1] with { Status = 201 }, frames[1] with { Verified = 1 }, frames[1] with { Done = true },
            frames[1] with { Sent = false }, frames[1] with { Receipt = "match" }, frames[1] with { Index = 1 } })
        {
            var copy = Frames();
            copy[1] = replacement;
            Assert.Throws<InvalidDataException>(() => UploadStudy.Review(copy));
        }
        frames[2] = frames[2] with { Status = 202 };
        Assert.Throws<InvalidDataException>(() => UploadStudy.Review(frames));
    }
}

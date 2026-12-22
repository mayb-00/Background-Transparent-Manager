using BTM.Core;
using Xunit;

public sealed class RolePlateTests
{
    private static ObservedProcess Sample(Role role, long created = 1) => new(7, created, 0, role, "example", 1024, 0, false);
    private static StudyPoint Point(params ObservedProcess[] processes) => new(DateTimeOffset.UnixEpoch, processes, true, null, "1");

    [Fact]
    public void ExcludesMissingAndDeduplicatesByIdentity()
    {
        var old = Sample(Role.Background);
        Assert.Equal(new RolePlate(5, 2, 3, 1, 3, 3072, 1, 1, 1), RolePlate.From([
            Point(old), Point(old, Sample(Role.Main, 2)), Point(Sample(Role.Tray, 3)),
            null, Point(Sample(Role.Main, 4)) with { Complete = false }]));
    }

    [Fact]
    public void UnavailableIsNotAZero()
    {
        foreach (var plate in new[] { RolePlate.From([]), RolePlate.From([null]), RolePlate.From([Point() with { Complete = false }]) })
        {
            Assert.False(plate.HasSample);
            Assert.Null(plate.Background);
            Assert.Null(plate.Tray);
            Assert.Null(plate.Main);
        }
        Assert.Equal(0, RolePlate.From([Point()]).Main);
    }

    [Fact]
    public void ConflictingClassificationsSuppressTheWholeSplit()
    {
        var plate = RolePlate.From([Point(Sample(Role.Main)), Point(Sample(Role.Background))]);
        Assert.Equal(1, plate.Processes);
        Assert.Null(plate.Main);
        Assert.Null(plate.Tray);
        Assert.Null(plate.Background);
    }

    [Fact]
    public void DemoMirrorsOnlyTheLastPointPerApp()
    {
        var plate = RolePlate.From(StudyExample.Shelf().Select((_, i) => StudyExample.Samples(i)[^1]));
        Assert.Equal(new RolePlate(4, 0, 2, 1, 3, 244L << 20, 1, 0, 2), plate);
    }
}

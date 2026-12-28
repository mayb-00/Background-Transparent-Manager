using BTM.Core;
using Xunit;

namespace BTM.Core.Tests;

public class ShellEntryTests
{
    [Fact]
    public void OnlyOneStableCombinationReportsRegistration()
    {
        static ShellEntry Item(int i) => new((i & 1) != 0, (i & 2) != 0, (i & 4) != 0, (i & 8) != 0, (i & 16) != 0);
        for (int a = 0; a < 32; ++a)
        {
            Assert.Equal(EntryReading.Unconfirmed, ShellEntry.Compare(Item(a), null));
            Assert.Equal(EntryReading.Unconfirmed, ShellEntry.Compare(null, Item(a)));
            for (int b = 0; b < 32; ++b)
            {
                var state = ShellEntry.Compare(Item(a), Item(b));
                var expected = (a, b) switch
                {
                    (27, 27) => EntryReading.Registered,
                    (0, 0) => EntryReading.NotObserved,
                    _ => EntryReading.Unconfirmed
                };
                Assert.Equal(expected, state);
            }
        }
        Assert.Equal(EntryReading.Unconfirmed, ShellEntry.Compare(null, null));
    }
}

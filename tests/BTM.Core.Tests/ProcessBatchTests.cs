using System.Diagnostics;
using System.Runtime.Versioning;
using BTM.App;
using Xunit;

namespace BTM.Core.Tests;

[SupportedOSPlatform("windows")]
public class ProcessBatchTests
{
    [Fact, Trait("Case", "OPEN-01"), Trait("Case", "REOPEN-04")]
    public void MatchesTheCurrentProcessOnceByExactLeafOnly()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var self = Process.GetCurrentProcess();
        string file = self.ProcessName + ".exe";
        int hits = 0;
        ProcessBatch.Visit([@"sub\" + file.ToUpperInvariant(), file], p =>
        {
            Assert.Equal(self.ProcessName, p.ProcessName, ignoreCase: true);
            if (p.Id == self.Id) hits++;
        });
        Assert.Equal(1, hits);
        ProcessBatch.Visit([self.ProcessName + "-" + Guid.NewGuid().ToString("N") + ".exe"],
            _ => Assert.Fail("A prefix must not count as a process match."));
    }

    [Theory, Trait("Case", "EXIT-06")]
    [InlineData("UAC_InputIndicatorOverlayWnd")]
    [InlineData("uac input indicator")]
    [InlineData("")]
    public void KnownInputIndicatorsAndMissingWindowIdentityAreVetoes(string name)
    {
        if (!OperatingSystem.IsWindows()) return;
        Assert.True(WindowGate.BlockedClass(name));
        Assert.False(WindowGate.BlockedClass("ExampleApplicationWindow"));
    }

    [Fact, Trait("Case", "EXIT-05")]
    public void PropagatesIncompleteReadInsteadOfReportingAnEmptySnapshot()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var self = Process.GetCurrentProcess();
        Assert.Throws<InvalidOperationException>(() => ProcessBatch.Visit([self.ProcessName + ".exe"],
            _ => throw new InvalidOperationException("synthetic conflict")));
    }
}

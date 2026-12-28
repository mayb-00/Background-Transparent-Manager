using BTM.Core;
using Xunit;

public class TaskEvidenceTests
{
    [Fact]
    public void AllSignalCombinationsCanOnlyAddProtection()
    {
        for (int mask = 0; mask < 16; mask++)
        {
            bool render = (mask & 1) != 0, capture = (mask & 2) != 0;
            bool complete = (mask & 4) != 0, stable = (mask & 8) != 0;
            var evidence = TaskEvidence.Assess(render, capture, complete, stable);
            Assert.False(evidence.ActionAuthorized);
            Assert.Equal(!complete || !stable || render || capture, evidence.Protect);
            if (!stable) Assert.Equal(AudioFact.Unknown, evidence.Audio);
            if (stable && render && capture) Assert.Equal(AudioFact.Both, evidence.Audio);
        }
        Assert.True(new TaskEvidence((AudioFact)99).Protect);
    }
}

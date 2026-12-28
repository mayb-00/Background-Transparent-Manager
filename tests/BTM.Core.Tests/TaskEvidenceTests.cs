using BTM.Core;
using Xunit;

public class TaskEvidenceTests
{
    [Theory]
    [InlineData(41, 42)]
    [InlineData(42, 41)]
    public void SharedSessionStillReportsItsExitedCreator(int creator, int survivor)
    {
        const int crossProcess = 0x0889000D;
        Assert.True(TaskEvidence.MatchesSession(0, (uint)survivor, new HashSet<int> { survivor }));
        Assert.False(TaskEvidence.MatchesSession(0, (uint)survivor, new HashSet<int> { creator }));
        foreach (int target in new[] { creator, survivor, 43 })
        {
            var match = TaskEvidence.MatchesSession(crossProcess, (uint)creator, new HashSet<int> { target });
            Assert.Null(match);
            var result = TaskEvidence.Assess(match == true, false, match.HasValue, true);
            Assert.Equal(AudioFact.Unknown, result.Audio);
            Assert.True(result.Protect);
            Assert.False(result.ActionAuthorized);
        }
    }

    [Fact] public void OnlyExactSuccessWithRepresentableProcessCanExcludeASession()
    {
        var group = new HashSet<int> { 12 };
        Assert.Null(TaskEvidence.MatchesSession(1, 12, group));
        Assert.Null(TaskEvidence.MatchesSession(-1, 11, group));
        Assert.Null(TaskEvidence.MatchesSession(0, 0, group));
        Assert.Null(TaskEvidence.MatchesSession(0, uint.MaxValue, group));
        Assert.Null(TaskEvidence.MatchesSession(0, 12, new HashSet<int>()));
    }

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

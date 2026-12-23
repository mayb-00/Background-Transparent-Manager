using BTM.Core;
using Xunit;

public class NeedHistoryTests
{
    [Fact]
    public void AllFiveAnswerWindowsOnlyRecommendThreeMatchingRecentAnswers()
    {
        UsageGoal?[] choices = [UsageGoal.Observe, UsageGoal.KeepAvailable, UsageGoal.FinishTasks, UsageGoal.PreferQuiet, null];
        int hits = 0;
        for (int i = 0; i < 3125; i++)
        {
            var history = new NeedHistory();
            for (int k = 625; k >= 1; k /= 5) history = history.Add(choices[i / k % 5]);
            var expected = (i % 125) switch { 0 => choices[0], 31 => choices[1], 62 => choices[2], 93 => choices[3], _ => null };
            foreach (var goal in Enum.GetValues<UsageGoal>())
            {
                var advice = history.Review(goal, new(), true, false);
                Assert.Equal(expected, advice.Suggested);
                if (expected != null)
                {
                    hits++;
                    Assert.Equal(expected == goal ? AdviceBasis.ConfirmGoal : AdviceBasis.ReviewGoal, advice.Basis);
                }
                Assert.Null(history.Review(goal, new(), false, false).Suggested);
                Assert.Null(history.Review(goal, new(), true, true).Suggested);
                Assert.Null(history.Review(goal, new(Gaps: 1), true, false).Suggested);
            }
        }
        Assert.Equal(400, hits);
    }
    [Theory]
    [InlineData("", AdviceBasis.NoChoices)]
    [InlineData("Q", AdviceBasis.MoreChoices)]
    [InlineData("TT", AdviceBasis.MoreChoices)]
    [InlineData("OOO?", AdviceBasis.Uncertain)]
    [InlineData("AAAQ", AdviceBasis.Changed)]
    public void ActivityCannotStandInForConsent(string answers, AdviceBasis reason)
    {
        var result = new NeedHistory(answers).Review(UsageGoal.Observe, new(Empty: 500), true, false);
        Assert.Equal(reason, result.Basis);
        Assert.Null(result.Suggested);
    }
    [Fact]
    public void ShiftUndoAndConflicts()
    {
        var h = new NeedHistory("TOAQQ").Add(UsageGoal.PreferQuiet);
        Assert.Equal("OAQQQ", h.Answers);
        Assert.Equal("OAQQ", h.Undo().Answers);
        foreach (var f in new BehaviorFacts[] { new(Background: 1), new(LoginChanges: 1), new(Returns: 1), new(Gaps: 1), new(-1) })
            Assert.Null(h.Review(UsageGoal.Observe, f, true, false).Suggested);
        Assert.Throws<InvalidDataException>(() => new NeedHistory("QA@"));
        Assert.Throws<InvalidDataException>(() => new NeedHistory("AAAAAA"));
        Assert.Throws<ArgumentOutOfRangeException>(() => h.Add((UsageGoal)42));
    }
}

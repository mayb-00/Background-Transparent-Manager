using BTM.Core;
using Xunit;

public sealed class BehaviorReviewTests
{
    [Fact]
    public void ComparisonRequiresAllIndependentConditions()
    {
        int cases = 0, comparable = 0;
        foreach (var kind in Enum.GetValues<OptionalBehavior>())
        foreach (var stage in Enum.GetValues<BehaviorStage>())
        foreach (var answer in Enum.GetValues<UserAssessment>())
        for (int flags = 0; flags < 16; flags++)
        {
            var row = BehaviorReview.Assess(kind, stage, answer,
                new((flags & 1) != 0, (flags & 2) != 0, (flags & 4) != 0, (flags & 8) != 0));
            cases++;
            if (row.Outcome == ReviewOutcome.Compare) comparable++;
            Assert.Equal(flags == 13 && stage != BehaviorStage.Unknown && answer == UserAssessment.Unwanted,
                row.Outcome == ReviewOutcome.Compare);
            if (answer is UserAssessment.Keep or UserAssessment.EssentialOrMixed)
                Assert.Equal(ReviewOutcome.Preserve, row.Outcome);
            if (row.Outcome != ReviewOutcome.Compare)
                Assert.Equal(ComparisonOutcome.NotComparable, BehaviorComparison.Check(row, 3, 0, true, true));
        }
        Assert.Equal(1024, cases);
        Assert.Equal(12, comparable);
    }

    [Theory]
    [InlineData(null, 0, true, true, ComparisonOutcome.NotComparable)]
    [InlineData(1, null, true, true, ComparisonOutcome.NotComparable)]
    [InlineData(1, -1, true, true, ComparisonOutcome.NotComparable)]
    [InlineData(1, 0, false, true, ComparisonOutcome.NotComparable)]
    [InlineData(0, 0, true, true, ComparisonOutcome.NoBaseline)]
    [InlineData(0, 1, true, true, ComparisonOutcome.Regression)]
    [InlineData(3, 0, true, false, ComparisonOutcome.Regression)]
    [InlineData(3, 0, false, false, ComparisonOutcome.Regression)]
    [InlineData(3, 4, true, true, ComparisonOutcome.Regression)]
    [InlineData(3, 2, true, true, ComparisonOutcome.StillPresent)]
    [InlineData(3, 0, true, true, ComparisonOutcome.NotSeenAgain)]
    public void NegativeControls(int? before, int? after, bool matched, bool normal, ComparisonOutcome expected)
    {
        var plan = BehaviorReview.Assess(OptionalBehavior.Promotion, BehaviorStage.InUse, UserAssessment.Unwanted,
            new(true, false, true, true));
        Assert.Equal(expected, BehaviorComparison.Check(plan, before, after, matched, normal));
    }

    [Fact]
    public void UndefinedValuesAreRejected()
    {
        var evidence = new BehaviorEvidence(true, false, true, true);
        Assert.Throws<ArgumentOutOfRangeException>(() => BehaviorReview.Assess((OptionalBehavior)99, 0, 0, evidence));
        Assert.Throws<ArgumentOutOfRangeException>(() => BehaviorReview.Assess(0, (BehaviorStage)99, 0, evidence));
        Assert.Throws<ArgumentOutOfRangeException>(() => BehaviorReview.Assess(0, 0, (UserAssessment)99, evidence));
    }
}

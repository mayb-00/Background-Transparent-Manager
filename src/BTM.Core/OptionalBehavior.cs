namespace BTM.Core;

// A checklist for the user's own observation. Neither a classifier nor an execution token.
public enum OptionalBehavior { Promotion, Recommendation, ExtraDownload, ExtraInstall }
public enum BehaviorStage { Unknown, Setup, InUse, AfterExit }
public enum UserAssessment { Unknown, Keep, Unwanted, EssentialOrMixed }
public enum ReviewOutcome { Preserve, AskUser, CheckStage, CheckIdentity, CheckSharing, CheckSource, CheckSetting, Compare }
public sealed record BehaviorEvidence(bool SameVersion, bool Shared, bool SourceConfirmed, bool SeparateOption);
public sealed record BehaviorReview(OptionalBehavior Behavior, BehaviorStage Stage, ReviewOutcome Outcome)
{
    public static BehaviorReview Assess(OptionalBehavior behavior, BehaviorStage stage, UserAssessment answer, BehaviorEvidence evidence)
    {
        if (!Enum.IsDefined(behavior) || !Enum.IsDefined(stage) || !Enum.IsDefined(answer))
            throw new ArgumentOutOfRangeException();
        ArgumentNullException.ThrowIfNull(evidence);
        var outcome = answer switch
        {
            UserAssessment.Keep or UserAssessment.EssentialOrMixed => ReviewOutcome.Preserve,
            UserAssessment.Unknown => ReviewOutcome.AskUser,
            _ when stage == BehaviorStage.Unknown => ReviewOutcome.CheckStage,
            _ when !evidence.SameVersion => ReviewOutcome.CheckIdentity,
            _ when evidence.Shared => ReviewOutcome.CheckSharing,
            _ when !evidence.SourceConfirmed => ReviewOutcome.CheckSource,
            _ when !evidence.SeparateOption => ReviewOutcome.CheckSetting,
            _ => ReviewOutcome.Compare
        };
        return new(behavior, stage, outcome);
    }
}

public enum ComparisonOutcome { NotComparable, Regression, NoBaseline, StillPresent, NotSeenAgain }
public static class BehaviorComparison
{
    // Counts refer to one behavior, the same stage and matched exposure. Zero is never a proof of prevention.
    public static ComparisonOutcome Check(BehaviorReview review, int? before, int? after, bool matched, bool normalUse)
    {
        if (!normalUse) return ComparisonOutcome.Regression;
        if (review.Outcome != ReviewOutcome.Compare || !matched || before is null or < 0 || after is null or < 0)
            return ComparisonOutcome.NotComparable;
        if (after > before) return ComparisonOutcome.Regression;
        if (before == 0) return ComparisonOutcome.NoBaseline;
        return after == 0 ? ComparisonOutcome.NotSeenAgain : ComparisonOutcome.StillPresent;
    }
}

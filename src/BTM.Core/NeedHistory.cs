namespace BTM.Core;

public enum AdviceBasis { Identity, Sharing, NoChoices, Uncertain, Changed, MoreChoices, ConfirmGoal, ReviewGoal, Caution }
public sealed record GoalAdvice(AdviceBasis Basis, UsageGoal? Suggested);

// Only explicit answers are inputs. No executable policy or inferred labels.
public sealed record NeedHistory
{
    public string Answers { get; }
    public NeedHistory(string answers = "")
    {
        if (answers.Length > 5 || answers.Any(c => !"OATQ?".Contains(c))) throw new InvalidDataException();
        Answers = answers;
    }
    public NeedHistory Add(UsageGoal? answer)
    {
        char c = answer switch
        {
            UsageGoal.Observe => 'O', UsageGoal.KeepAvailable => 'A', UsageGoal.FinishTasks => 'T',
            UsageGoal.PreferQuiet => 'Q', null => '?', _ => throw new ArgumentOutOfRangeException(nameof(answer))
        };
        return new((Answers.Length == 5 ? Answers[1..] : Answers) + c);
    }
    public NeedHistory Undo() => Answers.Length == 0 ? this : new(Answers[..^1]);
    public GoalAdvice Review(UsageGoal current, BehaviorFacts? facts, bool verified, bool shared)
    {
        if (!verified || !Enum.IsDefined(current) || facts is not { Valid: true }) return new(AdviceBasis.Identity, null);
        if (shared) return new(AdviceBasis.Sharing, null);
        if (Answers.Length == 0) return new(AdviceBasis.NoChoices, null);
        if (Answers[^1] == '?') return new(AdviceBasis.Uncertain, null);
        if (Answers.TakeLast(3).Distinct().Count() > 1) return new(AdviceBasis.Changed, null);
        if (Answers.Length < 3) return new(AdviceBasis.MoreChoices, null);
        var choice = Answers[^1] switch
        {
            'A' => UsageGoal.KeepAvailable, 'Q' => UsageGoal.PreferQuiet,
            'T' => UsageGoal.FinishTasks, _ => UsageGoal.Observe
        };
        if (facts.Gaps > 0 || facts.LoginChanges > 0 || facts.Returns > 0 ||
            choice == UsageGoal.PreferQuiet && facts.Background > 0)
            return new(AdviceBasis.Caution, null);
        return new(choice == current ? AdviceBasis.ConfirmGoal : AdviceBasis.ReviewGoal, choice);
    }
}

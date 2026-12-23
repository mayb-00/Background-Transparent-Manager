using BTM.Core;

// Each fixture is a separate private desktop worker. Only its own in-memory optional settings change.
internal static class OptionalTrial
{
    private static void Require(bool value)
    {
        if (!value) throw new InvalidDataException("Optional behavior counterexample");
    }

    private static async Task<int> Probe(LabProcess app, int index, string expected)
    {
        int total = 0;
        for (int i = 0; i < 3; i++)
        {
            string flags = await app.Send("feature-probe");
            Require(flags == expected);
            Require(app.Sample(Role.Background).Visible == (expected[0] == '1'));
            await app.Send("hide");
            Require(!app.Sample(Role.Background).Visible);
            // A normal notice and a user-initiated payload must still work.
            await app.Send("show");
            Require(app.Sample(Role.Background).Visible);
            await app.Send("hide");
            Require(await app.Send("sync") == "1024:1024:0");
            if (flags[index] == '1') total++;
        }
        return total;
    }

    internal static async Task Run()
    {
        string[] expected = ["0111", "1011", "1101", "1110"];
        foreach (var kind in Enum.GetValues<OptionalBehavior>())
        {
            using var app = await LabProcess.Open();
            Require(await app.Send("transfer") == "1024:1024:0");
            int index = (int)kind;
            var review = BehaviorReview.Assess(kind, kind == OptionalBehavior.ExtraInstall ? BehaviorStage.Setup : BehaviorStage.InUse,
                UserAssessment.Unwanted, new(true, false, true, true));
            Require(review.Outcome == ReviewOutcome.Compare);
            string initial = await app.Send("feature-read");
            Require(initial == "1111");
            int before = await Probe(app, index, initial);
            string changed = initial.Remove(index, 1).Insert(index, "0");
            Require(await app.Send($"feature-set:{initial}:{changed}") == "ok");
            Require(await app.Send("feature-read") == expected[index]);
            int after = await Probe(app, index, expected[index]);
            Require(BehaviorComparison.Check(review, before, after, true, true) == ComparisonOutcome.NotSeenAgain);
            Require(await app.Send($"feature-set:{changed}:{initial}") == "ok");
            Require(await app.Send("feature-read") == initial);
            Require(await Probe(app, index, initial) == 3);
            await app.End();
        }
        using var conflict = await LabProcess.Open();
        Require(await conflict.Send("feature-set:1111:0111") == "ok");
        Require(await conflict.Send("feature-set:0111:0011") == "ok");
        Require(await conflict.Send("feature-set:0111:1111") == "conflict");
        Require(await conflict.Send("feature-read") == "0011");
        await conflict.End();
        Console.WriteLine("Live: four isolated optional settings, user payload, notices, restoration and conflicting edits passed");
    }
}

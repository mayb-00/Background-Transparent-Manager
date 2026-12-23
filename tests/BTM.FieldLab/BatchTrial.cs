using BTM.Core;

// The only command this adapter issues is a cooperative EOF-style exit on a private fixture pipe.
// No production programs, process lookup by PID, termination or settings changes.
internal static class BatchTrial
{
    private static void Require(bool condition)
    {
        if (!condition) throw new InvalidDataException("Batch fixture contract failed");
    }
    private static PreservedInstance Identity(LabProcess app, string name)
    {
        var sample = app.Sample(Role.Background);
        return new(new(sample.Id, name, Role.Background, "Fixture", "Fixture/" + name), sample.Created);
    }

    internal static async Task Run(int rounds)
    {
        using var other = await LabProcess.Open();
        var keep = Identity(other, "preexisting");
        for (int round = 0; round < rounds; round++)
        {
            using var main = await LabProcess.Open();
            await main.Send("show");
            Require(main.Sample(Role.Main).Visible);
            using var helper = await LabProcess.Open();
            var target = Identity(helper, "session");
            await main.End();
            bool retain = round % 2 == 0;
            var scope = retain ? new[] { target.Instance, keep.Instance } : [target.Instance];
            var batch = new ResidualBatch(scope, retain ? [keep] : [], [target], [target.Instance]);
            int sent = 0;
            PreservedInstance[] Refresh()
            {
                var list = new List<PreservedInstance>();
                if (!helper.Exited) list.Add(Identity(helper, "session"));
                if (retain) list.Add(Identity(other, "preexisting"));
                return [.. list];
            }
            var result = await batch.RunAsync(Refresh, _ => helper.Exited,
                item => main.Exited && item == target && Identity(helper, "session") == item,
                async (item, step) =>
                {
                    Require(step == ResidualStep.RequestClose && item == target && ++sent == 1);
                    await helper.End();
                    return true;
                }, () => Task.Delay(15), default);
            Require(result == new ResidualResult(1, 1, 0, retain ? 1 : 0));
            Require(sent == 1 && helper.Exited && Identity(other, "preexisting") == keep);
        }
        await other.End();
        Console.WriteLine($"Live: {rounds} cooperative batch cycles, original fixture retained throughout");
    }
}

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

    private static async Task SameImage()
    {
        static PreservedInstance Pin(LabProcess child)
        {
            var sample = child.Sample(Role.Background);
            string path = Environment.ProcessPath!;
            return new(new(sample.Id, Path.GetFileName(path), Role.Background, "Worker", path), sample.Created);
        }
        using var original = await LabProcess.Open();
        var old = Pin(original);
        using var main = await LabProcess.Open();
        await main.Send("show");
        var start = main.Sample(Role.Main);
        Require(start.Visible);
        using var helper = await LabProcess.Open();
        using var concurrent = await LabProcess.Open();
        var target = Pin(helper);
        var other = Pin(concurrent);
        await main.End();
        var handles = new Dictionary<PreservedInstance, LabProcess>
            { [old] = original, [target] = helper, [other] = concurrent };
        PreservedInstance[] Current() => handles.Values.Where(child => !child.Exited).Select(Pin).ToArray();
        var batch = ResidualBatch.ForPinnedCohort(start.Created, [old], Current(), [target], [target]);
        var result = await batch.RunAsync(Current, p => handles[p].Exited,
            p => main.Exited && p == target && Pin(helper) == p,
            async (p, step) =>
            {
                Require(p == target && step == ResidualStep.RequestClose && Pin(helper) == target);
                await helper.End();
                return true;
            }, () => Task.CompletedTask, default);
        Require(result == new ResidualResult(1, 1, 0, 2) && Pin(original) == old && Pin(concurrent) == other);
        await concurrent.End();
        await original.End();
        Console.WriteLine("Live: same executable, prior and concurrent workers retained, only approved pipe closed");
    }

    internal static async Task Run(int rounds)
    {
        await SameImage();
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

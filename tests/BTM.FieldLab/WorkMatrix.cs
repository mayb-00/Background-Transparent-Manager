using BTM.Core;

internal static class WorkMatrix
{
    internal static void Verify()
    {
        // Independently scripted increments for three counters, four intervals, plus a missing or replaced instance.
        int count = 0;
        foreach (int fault in new[] { 0, 1, 2 })
        for (int script = 0; script < 4096; script++)
        {
            var work = new WorkReview();
            int cpu = 0, read = 0, write = 0;
            for (int step = 0; step <= 4; step++)
            {
                int bits = step == 0 ? 0 : (script >> (3 * (step - 1))) & 7;
                cpu += bits & 1; read += bits & 2; write += bits & 4;
                int birth = step == 4 && fault == 1 ? 2 : 1;
                var job = new ObservedProcess(7, birth, 0, Role.Background, "lab", 0, cpu, false)
                    { Io = step == 3 && fault == 2 ? null : new IoTotals((ulong)read, (ulong)write) };
                work.Add(new(DateTimeOffset.UnixEpoch.AddSeconds(step * 5), [job], true, null, "1"));
            }
            CounterTrend Expected(int mask) => fault == 1 || fault == 2 && mask != 1 ? CounterTrend.Unknown :
                (script & (mask << 9)) == 0 ? CounterTrend.NoIncrease :
                (script & (mask << 6)) == 0 ? CounterTrend.Increase : CounterTrend.Repeated;
            var actual = work.Current;
            if (actual.Cpu != Expected(1) || actual.Reads != Expected(2) || actual.Writes != Expected(4))
                throw new InvalidDataException($"work script {script}, fault {fault}");
            count++;
        }
        Console.WriteLine($"Work matrix: {count} CPU/read/write scripts, turnover and missing counters passed");
    }
}

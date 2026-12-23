using BTM.App;
using BTM.Core;

// Timing model, not a measurement of Windows entry point usage or user intent.
internal static class TimingMatrix
{
    internal static void Verify()
    {
        int total = 0;
        foreach (int duration in new[] { 100, 500, 1000, 2000, 5000, 10000 })
        foreach (int cost in new[] { 0, 50, 250 })
        {
            int regular = 0, fast = 0;
            for (int launch = 1; launch <= 5000; launch += 25)
            {
                if (5000 + cost < launch + duration) regular++;
                var track = new ActivationTrack("1");
                var start = DateTimeOffset.UnixEpoch;
                track.Observe(new(start, [], true, 0, "1"), TimeSpan.Zero);
                for (int t = ArrivalHint.IntervalMs; t <= 5000; t += ArrivalHint.IntervalMs)
                {
                    bool hint = launch <= t && t < launch + duration;
                    if (track.Request(TimeSpan.FromMilliseconds(t), hint, false) != WakeReason.NameHint) continue;
                    var live = t + cost < launch + duration;
                    var main = new ObservedProcess(1, start.AddMilliseconds(launch).UtcTicks, 0, Role.Main, "test", 0, 0, false);
                    var result = track.Observe(new(start.AddMilliseconds(t + cost), live ? [main] : [], true, 0, "1"),
                        TimeSpan.FromMilliseconds(t + cost));
                    if (result == ActivationChange.Appeared) fast++;
                    else if (result != ActivationChange.None) throw new InvalidDataException();
                    break;
                }
                total++;
            }
            int Expected(int interval) => Math.Clamp((duration - cost) / 25, 0, interval / 25) * (5000 / interval);
            if (regular != Expected(5000) || fast != Expected(ArrivalHint.IntervalMs)) throw new InvalidDataException("timing");
            if (cost == 50) Console.WriteLine($"model life_ms={duration} confirmation_ms={cost} regular={regular}/200 quick={fast}/200");
        }
        Console.WriteLine($"Timing model: {total} phase/lifetime/verification combinations passed");
    }
}

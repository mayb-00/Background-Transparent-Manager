namespace BTM.Core;

// Deterministic, offline examples for comparison and accessibility review. Never use as real evidence.
public static class StudyExample
{
    public static StudyRule[] Cards() =>
    [
        new(1, "示例播放器", "Example\\Player", "Example", "1.0", [new("player.exe", Role.Main, "播放器"),
            new("helper.exe", Role.Background, "缓存组件")], ["ExampleCache"]),
        new(1, "示例编辑器", "Example\\Editor", "Example", "2.0", [new("editor.exe", Role.Main, "编辑器")], ["ExampleCache"])
    ];
    public static StudyPoint[] Samples(int index)
    {
        var start = DateTimeOffset.UnixEpoch.AddYears(55);
        var points = new List<StudyPoint>();
        for (int i = 0; i < 25; ++i)
        {
            var at = start.AddSeconds(5 * i);
            var processes = new List<ObservedProcess>();
            if (index == 0)
            {
                if (i is >= 1 and < 8 or >= 20) processes.Add(new(10, start.AddSeconds(i < 8 ? 4 : 99).UtcTicks, 0,
                    Role.Main, "播放器", (140L + i * 2) << 20, i * 1000000L, true, ParentHint.Shell));
                if (i is >= 1 and < 16 or >= 20) processes.Add(new(11, start.AddSeconds(i < 16 ? 5 : 100).UtcTicks, 10,
                    Role.Background, "缓存组件", (18L + i % 5) << 20, i * 150000L, false));
            }
            else if (i is >= 2 and < 19) processes.Add(new(12, start.AddSeconds(9).UtcTicks, 0, Role.Main, "编辑器", 96L << 20, i * 100000L, i < 12));
            points.Add(new(at, [.. processes], true, index == 0 && i >= 18 ? 1 : 0, index == 0 ? "1.0" : "2.0"));
        }
        return [.. points];
    }
}

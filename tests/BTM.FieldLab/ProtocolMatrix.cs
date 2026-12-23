using BTM.Core;

// Independent scripts: a letter is one sample, separated by five seconds.
internal static class ProtocolMatrix
{
    internal static void Verify()
    {
        string[] names = ["douyin", "chrome", "msedge", "firefox", "vlc", "weixin", "qq", "cloudmusic", "steam",
            "baidunetdisk", "wps", "creative cloud", "code"];
        (string Frames, int Cycles, Coverage Level)[] cases =
        [
            ("---", 0, Coverage.L1), ("M--", 0, Coverage.L2), ("-M-", 0, Coverage.L2),
            ("-M--", 1, Coverage.L3), ("-M----", 1, Coverage.L3), ("-M--N--", 2, Coverage.L3),
            ("-M-N--", 0, Coverage.L2), ("-MN--", 0, Coverage.L2), ("-MBB", 0, Coverage.L2),
            ("-MTT", 0, Coverage.L2), ("-MH--", 1, Coverage.L3), ("BM--", 0, Coverage.L2),
            ("-M--?", 0, Coverage.L0), ("-M--!--", 0, Coverage.L1), ("-M--?N--", 0, Coverage.L2),
            ("-M--?-N--", 1, Coverage.L3), ("-M--B", 1, Coverage.L3), ("-M--N--P--", 3, Coverage.L3)
        ];
        int total = 0;
        foreach (var name in names)
        foreach (var test in cases)
        foreach (bool shared in new[] { false, true })
        {
            var card = new StudyRule(1, "Lab", "Test", "Lab", "1", [new(name + ".exe", Role.Main, "Main"),
                new("worker.exe", Role.Background, "Worker"), new("tray.exe", Role.Tray, "Tray")], []);
            StudyRule[] library = shared ? [card with { Components = [new("other.exe", Role.Main, "Other"), card.Components[1]] }] : [];
            var trace = new LifecycleTrace(card);
            StudyPoint? point = null;
            int step = 0;
            foreach (char f in test.Frames)
            {
                int id = f switch { 'M' or 'H' => 1, 'N' => 2, 'P' => 3, 'B' => 4, 'T' => 5, '-' or '?' or '!' => 0, _ => throw new InvalidDataException() };
                var program = card.Components[id == 4 ? 1 : id == 5 ? 2 : 0];
                point = new(DateTimeOffset.UnixEpoch.AddSeconds(step++ * 5), id == 0 ? [] :
                    [new(id, id, 0, program.Role, program.Label, 0, 0, f != 'H')], f != '?', 0, f == '!' ? "2" : "1");
                trace.Add(point);
            }
            var report = StudyProtocol.Review(card, library, point, trace);
            if (Adaptation.Assess(card, library, point, trace).Level != test.Level || report.Cycles != test.Cycles ||
                report.Needs.Contains(SampleNeed.Sharing) != shared || !report.Needs.Contains(SampleNeed.VerifyTask) ||
                report.Needs.Contains(SampleNeed.Repeat) != (test.Cycles == 1)) throw new InvalidDataException(test.Frames);
            total++;
        }
        Console.WriteLine($"Protocol: {total} product/script/sharing cases passed");
    }
}

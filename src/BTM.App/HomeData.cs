using BTM.Core;

namespace BTM.App;

// Everything in this snapshot is presentation-only. No card can supply a launch command.
internal sealed record HomeItem(string Name, string Version, StudyPoint? Point, StudyRule? Card,
    BehaviorFacts Facts, bool Shared = false, bool Broken = false, bool Quiet = false, Dashboard? Dashboard = null)
{
    internal bool Native => Card == null;
    internal string Key => Card?.Key ?? "@native";
    internal bool Changed => Point is not { Complete: true } || string.IsNullOrWhiteSpace(Point.Version) ||
        Point.Version == "未知" || Version != Point.Version;
    internal string Status => Point?.State switch
    {
        RuntimeState.Absent => "未在运行",
        RuntimeState.Background => "仅后台组件",
        RuntimeState.Tray => "托盘运行",
        RuntimeState.MainHidden => "未见主窗口",
        RuntimeState.Visible => "使用中",
        _ => "待核对"
    };
    internal string Advice => Broken ? "未能读取完整信息，请重新检查。" : Native ? Dashboard?.Status ?? "请打开管理详情核对。" : Facts.Advice(Changed, Shared);
    internal bool Attention => Changed || Shared || Broken || Facts.LoginChanges > 0 || Facts.Returns > 0 ||
        Native && Dashboard?.Action is ManagementAction.Recover or ManagementAction.Preview;
}

internal static class HomeData
{
    internal static HomeItem[] Read(bool demo, CancellationToken token)
    {
        var result = new List<HomeItem>();
        if (demo)
        {
            var cards = StudyExample.Shelf();
            for (int i = 0; i < cards.Length; i++)
            {
                var series = new StudySeries();
                foreach (var p in StudyExample.Samples(i)) series.Add(p);
                result.Add(new(cards[i].Name, cards[i].Version, series.Last, cards[i], series.Behavior.Facts,
                    Shared: cards.Any(other => other != cards[i] && cards[i].Shares(other))));
            }
            return [.. result];
        }
        if (LabProfile.Current is { } profile)
        {
            try
            {
                var scan = new WindowsInventory(profile.Rule).Scan();
                var dashboard = Dashboard.Read(scan);
                var quiet = profile.LaunchId != null && new LaunchPreferenceStore(profile.LaunchId, PreferenceKind.Quiet).HasRecord() == true;
                result.Add(new(profile.Rule.DisplayName, profile.Version, StudyInventory.FromSnapshot(scan), null, new(),
                    Quiet: quiet, Dashboard: dashboard));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            { result.Add(new(profile.Rule.DisplayName, profile.Version, null, null, new(), Broken: true)); }
        }
        else if (File.Exists(Path.Combine(AppContext.BaseDirectory, "rules", "app.json")))
        {
            try
            {
                var scan = Program.Load(false);
                result.Add(new(scan.Name, scan.Install.Version ?? "未知", StudyInventory.FromSnapshot(scan), null, new(),
                    Dashboard: new Dashboard("只读扫描", ManagementAction.Preview)));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            { result.Add(new("默认规则", "未知", null, null, new(), Broken: true)); }
        }
        var cardsOnDisk = StudyLibrary.Load().Select(p => p.Rule).OrderBy(c => c.Name).ToArray();
        foreach (var card in cardsOnDisk)
        {
            token.ThrowIfCancellationRequested();
            var shared = cardsOnDisk.Any(other => other != card && card.Shares(other));
            try { result.Add(new(card.Name, card.Version, StudyInventory.Read(card), card, StudyLibrary.Facts(card), shared)); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { result.Add(new(card.Name, card.Version, null, card, new(), shared, Broken: true)); }
        }
        return [.. result];
    }
}

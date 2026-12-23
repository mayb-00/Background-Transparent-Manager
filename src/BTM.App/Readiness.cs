using BTM.Core;
using Microsoft.Win32;
using System.Text;
using System.Text.Json;

namespace BTM.App;

// Inventory of recovery obligations, never an uninstall permit. Every string in the
// feedback capsule is a fixed category, enum name or numeric build version.
internal sealed record Readiness(string Version, string Journal, string Recovery, string Session,
    string Desktop, string StartMenu, int? LoginReceipts, int? Cards, int? SharedPairs, int? LinkRecords,
    int? PendingUpdates, int? UnverifiedCards)
{
    private HandoffStep[] Steps => HandoffReview.Plan(Journal, Recovery, Session, Desktop, StartMenu,
        LinkRecords, LoginReceipts, Cards, SharedPairs, PendingUpdates, UnverifiedCards);
    public string[] Checklist => Steps.Select(s => s.ToString()).ToArray();
    public bool ReviewNeeded => Steps.Any(s => s != HandoffStep.VerifyOtherAccounts);
    private string Guidance() => string.Join(Environment.NewLine, Steps.Select(s => s switch
    {
        HandoffStep.WaitForSession => "请等待本次受管会话结束，不要覆盖或移动程序。",
        HandoffStep.VerifyOriginalBuild => "会话或链接未完整检查。请用原授权版在原账户下复核。",
        HandoffStep.InspectRecovery => "事务与恢复状态未能对应。先保留原目录和独立恢复包，勿继续迁移。",
        HandoffStep.KeepManagedDeployment => "仍在管理。关闭管家不等于已恢复，先保留当前部署和恢复材料。",
        HandoffStep.CheckLinks => "请核对额外链接及归属记录，勿覆盖用户原快捷方式。",
        HandoffStep.ResolveLoginReceipts => "其他登录项回执未清或未知，需独立核对。",
        HandoffStep.CheckLibrary => "知识库读取不完整或计数异常，请检查卡片与本地偏好。",
        HandoffStep.ReviewCardVersions => "请逐卡复核版本及签名，旧记录不作为新版授权。",
        HandoffStep.ReviewSharedUse => "存在共享声明或依赖未知，不按单卡判断组件归属。",
        _ => "本次不覆盖其他账户、会话与全部旧版部署，请另行核实。"
    }));
    private static T Try<T>(Func<T> check, T unavailable)
    {
        try { return check(); }
        catch (Exception e) when (e is not OutOfMemoryException) { return unavailable; }
    }
    private static int Receipts(string name)
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrEmpty(local)) throw new InvalidDataException();
        var root = Path.Combine(local, "BTM", name);
        ShortcutStore.CheckDirectory(root, true);
        try { return Directory.EnumerateFiles(root, "*.json").Count(); }
        catch (DirectoryNotFoundException) { return 0; }
    }
    internal static Readiness Inspect()
    {
        var profile = LabProfile.Current;
        var journal = new MachineJournal();
        string phase = "Unknown", recovery = "Unavailable";
        try
        {
            var b = journal.Load(out var first);
            phase = b?.Phase.ToString() ?? "None";
            if (b == null) recovery = "NotRequired";
            else if (profile?.Host is { } host)
            {
                var review = host.ReviewRecovery();
                var states = review.Items.Select(i => i.State).ToArray();
                recovery = states.Contains(RecoveryState.Unreadable) ? "Unreadable" : states.Contains(RecoveryState.Conflict) ? "Conflict" :
                    states.All(s => s == RecoveryState.Released) && b.Phase == Phase.Restored ? "Released" :
                    states.All(s => s == RecoveryState.ManagedValue) && b.Phase == Phase.Managed ? "ManagedValues" : "NeedsReview";
            }
            _ = journal.Load(out var second);
            if (first != second) recovery = "Changed";
        }
        catch (Exception e) when (e is not OutOfMemoryException) { recovery = "Unavailable"; }
        string Link(bool start) => profile?.LaunchId == null ? "NotChecked" :
            Try(() => DesktopShortcuts.For(profile, start).Inspect().ToString(), "Unknown");
        int? count = null, overlap = null, changed = null, unknown = null;
        try
        {
            var cards = StudyLibrary.Load(true).Select(x => x.Rule).ToArray();
            int upgrades = 0, invalid = 0;
            foreach (var card in cards)
            {
                _ = StudyLibrary.Goal(card);
                _ = StudyLibrary.Needs(card);
                _ = StudyLibrary.Facts(card);
                string? version = Try(() => StudyInventory.CheckVersion(card), null);
                if (string.IsNullOrWhiteSpace(version) || version == "未知") invalid++;
                else if (version != card.Version) upgrades++;
            }
            overlap = cards.Select((c, i) => cards.Skip(i + 1).Count(c.Shares)).Sum();
            changed = upgrades; unknown = invalid; count = cards.Length;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { /* unknown is not zero */ }
        return new(typeof(Readiness).Assembly.GetName().Version!.ToString(3), phase, recovery,
            profile?.LaunchId == null ? "NotChecked" : Try(() => LaunchSlot.Peek(profile.LaunchScope).ToString(), "Unknown"),
            Link(false), Link(true), Try<int?>(() =>
            {
                using var ledger = Registry.CurrentUser.OpenSubKey(@"Software\BTM\LoginReceipts");
                return ledger?.ValueCount ?? 0;
            }, null), count, overlap, Try<int?>(() => Receipts("Shortcuts") + Receipts("StartLinks"), null), changed, unknown);
    }
    internal string Report()
    {
        static string N(int? n) => n?.ToString() ?? "未知";
        return string.Join(Environment.NewLine,
            ReviewNeeded ? "有待核对项目。请保留现有部署和独立恢复包。" : "本次未发现待处理记录。仍需手动核对其他账户及旧版部署。",
            "本次为只读预检，不会暂停、迁移、恢复或卸载。未知不视作通过。", "",
            $"管理事务：{Journal}　恢复核对：{Recovery}",
            "NotChecked 表示当前构建未检查；Unavailable 表示无法核对，不代表备份损坏。",
            "ManagedValues 表示仍在管理，Released 仅描述已释放的事务记录。",
            $"当前构建会话：{Session}　其他登录项回执：{N(LoginReceipts)}",
            $"桌面：{Desktop}　开始菜单：{StartMenu}　链接记录：{N(LinkRecords)}",
            $"知识卡：{N(Cards)}　重叠对数：{N(SharedPairs)}　版本不同：{N(PendingUpdates)}　未核实：{N(UnverifiedCards)}", "",
            "本次待办", Guidance(), "", "迁移或移除前的顺序", "1　先停止限时观察和维护，等待受管会话结束；不要删除原目录。",
            "2　核对受管链接，在原授权版管理详情中按需逐项移除。StaleTarget 表示指向其他部署。",
            "3　应用中心 → 本机管理，核对并单独恢复其他登录项。",
            "4　管理详情 → 启动项，核对备份；如需解除，使用原授权版明确确认恢复，再运行预检。",
            "5　版本不符、冲突、恢复包无法核验时停止；不运行来历不明的脚本。",
            "6　新旧目录并排核验；卡片更新用应用菜单预览。旧启动授权不自动迁移。", "",
            "可选反馈　/　以下内容可自行审阅、复制并附复现步骤；不自动上传。", JsonSerializer.Serialize(this));
    }
    internal static int Check()
    {
        using var stream = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false));
        try
        {
            var result = Inspect();
            stream.WriteLine(JsonSerializer.Serialize(result));
            return result.ReviewNeeded ? 1 : 0;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { stream.WriteLine("{\"error\":\"unavailable\"}"); return 2; }
    }
}

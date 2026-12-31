using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using BTM.Core;

namespace BTM.App;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["--lifecycle" or "--lifecycle-tray"])
        {
            ApplicationConfiguration.Initialize();
            return LifeDesk.Open(args[0] == "--lifecycle-tray");
        }
        if (args is ["--close-preferences"])
        {
            ApplicationConfiguration.Initialize();
            PreferenceManager.Open();
            return 0;
        }
        if (args is ["--native-watch"])
        {
            ApplicationConfiguration.Initialize();
            using var panel = new Mutex(false, @"Global\BTM.NativeWatch", out bool first);
            if (!first)
            {
                if (EventWaitHandle.TryOpenExisting(NativeWatchForm.ShowRequest, out var request))
                {
                    using (request) request.Set();
                    return 0;
                }
                MessageBox.Show("已有后台核对，请查看原会话的托盘。", "见微"); return 2;
            }
            try
            {
                var profile = CatalogRuntime.ExitRound.Profile();
                using var form = new NativeWatchForm(CatalogRuntime.ExitRound.NativeBinding(profile), CatalogRuntime.ExitRound.Watch);
                Application.Run(form);
                return 0;
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            { MessageBox.Show("后台核对未能启动。需要普通权限、受审版本和可读策略。", "见微"); return 2; }
        }
        if (args.Contains("--catalog-login")) return args is ["--catalog-login", var loginId] ? CatalogLogin.Report(loginId) : 2;
        if (args.Contains("--shell-entry")) return args is ["--shell-entry", var entryId] ? ShellEntryReader.Report(entryId) : 2;
        if (args.Contains("--saved-close")) return args is ["--saved-close"] ? NativePreference.Report() : 2;
        if (args is ["--upload-review"]) return PreferenceReplay.Report(upload: true);
        if (args is ["--transfer-plan"]) return PreferenceReplay.Report(plan: true);
        if (args is ["--transfer-review"]) return PreferenceReplay.Report(transfer: true);
        if (args is ["--preference-review"]) return PreferenceReplay.Report();
        if (args.Any(a => a.StartsWith("--catalog-inquiry", StringComparison.OrdinalIgnoreCase)) &&
            args is not ["--catalog-inquiry" or "--catalog-inquiry-replay", _]) return 2;
        if (args is ["--catalog-inquiry", var inquiryId]) return CatalogInquiry.Report(inquiryId, false);
        if (args is ["--catalog-inquiry-replay", var replayId]) return CatalogInquiry.Report(replayId, true);
        if (args is ["--catalog-residual-check", var residualId]) return CatalogRuntime.ResidualCheck(residualId);
        if (args.Contains("--catalog-residual-check")) return 2;
        if (args is ["--catalog-departure", var departureId]) return CatalogRuntime.Departure(departureId);
        if (args.Contains("--catalog-departure")) return 2;
        if (args is ["--catalog-sketch", var sketchId]) return CatalogDiscovery.Sketch(sketchId);
        if (args is ["--catalog-suggest", var product, var intent]) return CatalogDiscovery.Report(product, intent);
        if (args is ["--catalog-intake", var intakeId]) return CatalogIntake.Report(intakeId);
        if (args is ["--catalog-activity", var activityId]) return AudioActivity.Report(activityId);
        if (args is ["--catalog-drift", .. var driftIds]) return CatalogDrift.Report(driftIds);
        if (args is ["--catalog-arrivals", var arrivalDuration, .. var arrivalIds]) return CatalogArrivals.Report(arrivalDuration, arrivalIds);
        if (args is ["--catalog-policy", var policyId, var lifetime]) return CatalogPolicy.Report(policyId, lifetime);
        if (args is ["--catalog-window", var windowId, var windowSeconds]) return QuietObservation.Report(windowId, windowSeconds, follow: true, window: true);
        if (args is ["--catalog-after", var watched, var limit]) return QuietObservation.Report(watched, limit, follow: true);
        if (args is ["--catalog-quiet", var targetId, var duration]) return QuietObservation.Report(targetId, duration);
        if (args is ["--catalog-watch", var id, var seconds]) return CatalogWatch.Report(id, seconds);
        if (args is ["--catalog-check"]) return CatalogDesk.Report();
        if (args is ["--catalog-glance"]) return CatalogDesk.Report(true);
        if (args is ["--catalog"] or ["--catalog-quick"])
        {
            ApplicationConfiguration.Initialize();
            Application.Run(new CatalogDesk(args[0] == "--catalog-quick"));
            return 0;
        }
        if (args.Contains("--survey-apps")) return AppSurvey.Run(args);
        if (args.Contains("--await-card")) return ArrivalCommand.Run(args);
        if (args.Contains("--readiness")) return args.Length == 1 ? Readiness.Check() : 2;
        static bool CardReview(string arg) => arg is "--plan-cards" or "--study-cards" or "--discover-cards" or "--trace-cards";
        if (args.Any(CardReview)) return CardReview(args[0]) ? StudyReport.Review(args) : 2;
        if (args.Any(arg => arg is "--check-rule" or "--compare-rules" or "--check-card" or "--compare-cards")) return RulePicker.Review(args);
        if (args.Any(arg => arg.StartsWith("--launch", StringComparison.OrdinalIgnoreCase)))
            return Launch(args);
        var example = args.Contains("--example");
        if (args is ["--manage"] or ["--restore"] or ["--repair"])
        {
            ApplicationConfiguration.Initialize();
            return ManagementDialog.Confirm(args[0] == "--restore", args[0] == "--repair");
        }
        if (args.Contains("--report") || args is ["--check-host"])
        {
            using var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
            try
            {
                if (args is ["--check-host"])
                {
                    var profile = LabProfile.Current;
                    if (profile?.Host is not { } host) throw new InvalidOperationException("本构建无宿主机授权。");
                    host.Preflight(true);
                    var scan = Load(false);
                    var receipt = new MachineJournal().Load()!;
                    var priorVerified = ManagedSession.Candidate(profile, scan) &&
                        new ManagedSession(profile).MatchesPrior(scan, scan.Processes,
                            host.Recovery ? receipt.Started : DateTimeOffset.UtcNow);
                    var helper = priorVerified && scan.Processes.Any(p => p.File.Equals(
                        Path.GetFileName(profile.Rule.Task.Target), StringComparison.OrdinalIgnoreCase));
                    output.WriteLine(JsonSerializer.Serialize(new { scan.Enabled, phase = receipt.Phase.ToString(), helper,
                        priorVerified, priorCount = scan.Processes.Length, scan.ServicesRunning }));
                    return 0;
                }
                var options = new JsonSerializerOptions { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
                output.WriteLine(JsonSerializer.Serialize(Load(example), options));
                return 0;
            }
            catch (Exception ex)
            {
                output.WriteLine(JsonSerializer.Serialize(new { error = ex.Message, type = ex.GetType().Name,
                    code = ex.HResult }));
                return 1;
            }
        }
        ApplicationConfiguration.Initialize();
        try
        {
            if (args is [] or ["--home"] or ["--home", "--example"])
            {
                Application.Run(new HomeForm(example));
                return 0;
            }
            if (args is ["--follow"])
            {
                using var watch = new StudyCenter();
                watch.StartWatching();
                Application.Run(watch);
                return 0;
            }
            if (args is ["--center"] or ["--center", "--example"]) { Application.Run(new StudyCenter(example)); return 0; }
            Rule? selected = null;
            if (!example && LabProfile.Current == null && !File.Exists(Path.Combine(AppContext.BaseDirectory, "rules", "app.json")))
            {
                using var welcome = new WelcomeForm();
                var choice = welcome.ShowDialog();
                if (choice == DialogResult.Retry) { Application.Run(new StudyCenter()); return 0; }
                if (choice != DialogResult.OK) return 0;
                selected = welcome.Selected;
                example = selected == null;
            }
            Application.Run(new MainForm(example, selected));
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            MessageBox.Show(ex.Message, "无法初始化管家，请核对恢复包和本机规则", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
        return 0;
    }

    private static int Launch(string[] args)
    {
        ApplicationConfiguration.Initialize();
        try
        {
            if (args is not ["--launch", var id] || !LaunchRequest.IsAppId(id) ||
                LabProfile.Current is not { CanManage: true } profile || !LaunchRequest.Matches(args, profile.LaunchId))
                throw new InvalidOperationException("此命令未匹配本构建已登记的受管应用。请打开管家核对授权，或使用原快捷方式。");
            ManagedSession.RequireDesktop(profile);
            using var tray = new LaunchTray(profile);
            Application.Run(tray);
            return tray.Result;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            MessageBox.Show(ex.Message, "未启动受管应用", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 1;
        }
    }

    internal static AppSnapshot Load(bool example)
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess)
            throw new PlatformNotSupportedException("请使用 Windows 64 位环境");
        if (!example && LabProfile.Current is { } profile) return new WindowsInventory(profile.Rule).Scan();
        var path = Path.Combine(AppContext.BaseDirectory, example ? "samples/example.json" : "rules/app.json");
        if (!File.Exists(path)) throw new FileNotFoundException("找不到本地规则，请检查程序目录中的规则文件。");
        if (new FileInfo(path).Length > 65536) throw new InvalidDataException("规则文件过大，未执行扫描。");
        var rule = Rule.Parse(File.ReadAllText(path));
        if (!example) return new WindowsInventory(rule).Scan();
        return new(DateTimeOffset.Now, rule.DisplayName, new(Installation.Verified, @"C:\Example\Player", "1.0", "虚构数据"), false,
            [new("登录启动",rule.Run.Value,"登录启动项",Startup.Missing,"未配置"),
             new("计划任务",rule.Task.Path,"后台任务",Startup.Enabled,"登录时、每小时重复"),
             new("系统服务","ExampleCache","缓存服务",Startup.Enabled,"随系统自动启动",true),
             new("系统服务","ExampleRepair","修复服务",Startup.Manual,"按需启动",false)],
            [new(42, "helper.exe", Role.Background, "后台组件", @"C:\Example\Player\helper.exe")], [], true);
    }
}

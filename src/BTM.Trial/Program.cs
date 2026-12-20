using System.Diagnostics;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace BTM.App;

// No session manager, arbitrary rule file or permanent apply command.
internal static class Program
{
    private const string Title = "后台透明管家 · 本机启动配置往返验证";
    [STAThread]
    private static int Main(string[] args)
    {
        bool check = args is ["--check"];
        if (args.Length > 0 && !check && args is not ["--confirm"]) return 5;
        if (!check) ApplicationConfiguration.Initialize();
        try
        {
            var trial = new HostScope(LabProfile.Current ?? throw new InvalidOperationException("此构建没有核准的本机试验配置。"));
            trial.Preflight();
            if (check) return Report(trial.Recovery ? "recovery-pending" : "ready", trial.App, 0);
            using var identity = WindowsIdentity.GetCurrent();
            bool admin = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
            if (!admin)
            {
                if (args.Length > 0) throw new UnauthorizedAccessException("未获得同一账号的管理员权限。");
                using var child = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--confirm")
                    { Verb = "runas", UseShellExecute = true, WorkingDirectory = Environment.SystemDirectory });
                if (child == null) throw new InvalidOperationException("未启动授权窗口。");
                child.WaitForExit(); return child.ExitCode;
            }
            using var gate = new Mutex(false, @"Global\BTM.M2.StartupTransaction");
            try { if (!gate.WaitOne(0)) throw new InvalidOperationException("另一项操作正在执行。"); }
            catch (AbandonedMutexException) { }
            trial.Preflight();
            var action = trial.Recovery ? "存在未完成事务。仅尝试继续恢复原设置。" :
                "① " + (trial.IncludesLogin ? "暂时移除当前用户原有的登录启动项，" : "") +
                "暂时禁用守护计划任务，预热服务由自动改为手动。\n② 立即回读，然后按相反顺序恢复并复核。";
            var note = "仅限本机，可能影响其他用户。会写入本地恢复记录。不修改启动偏好、不启动或停止服务、不结束进程、不重启。\n\n若配置冲突会停止覆盖，可能需要手动恢复。确认后请勿中断。";
            if (MessageBox.Show($"{trial.App}\n\n{action}\n\n{note}\n\n确认执行？", Title, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return 2;
            trial.Execute();
            MessageBox.Show("原始配置已回读确认。计划任务已启用，预热服务为自动、停止，" +
                (trial.IncludesLogin ? "登录项及值类型已恢复。" : "登录项仍不存在。") + "未保留接管状态。", Title);
            return 0;
        }
        catch (System.ComponentModel.Win32Exception e) when (!check && e.NativeErrorCode == 1223) { return 2; }
        catch (Exception ex)
        {
            if (check) return Report("blocked", ex.Message, 1);
            MessageBox.Show(ex.Message + "\n请保留恢复包并核对本机状态。", Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return 1;
        }
    }
    private static int Report(string status, string detail, int code)
    {
        using var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false));
        output.WriteLine(JsonSerializer.Serialize(new { status, detail })); return code;
    }
}

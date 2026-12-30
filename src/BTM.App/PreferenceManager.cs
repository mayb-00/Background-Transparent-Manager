using BTM.Core;
using System.Security.Principal;

namespace BTM.App;

internal static class PreferenceManager
{
    internal static void Open(Form? owner = null)
    {
        using var user = WindowsIdentity.GetCurrent();
        using var lease = new Mutex(false, @"Global\BTM.ClosePreferences", out bool first);
        if (!first || new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator))
        {
            MessageBox.Show("请在普通权限下只打开一个设置管理窗口。");
            return;
        }
        using var view = new PreferenceView { ShowInTaskbar = true };
        var controller = new Controller(view);
        controller.Bind();
        if (owner == null) Application.Run(view); else view.ShowDialog(owner);
    }

    private sealed class Controller(PreferenceView view)
    {
        private PreferencePreview? current;
        private CancellationTokenSource? running;
        private string App => view.Apps.SelectedIndex == 0 ? "ldplayer" : "douyin";
        private static string Label(string value) => value switch
        {
            "tray" => "最小化到托盘", "confirm" => "弹窗确认", "exit" => "直接退出", _ => "未知"
        };
        private void Report(string text)
        {
            if (view.InvokeRequired) { view.Invoke(() => Report(text)); return; }
            if (view.Details.TextLength > 24000) view.Details.Clear();
            view.Details.AppendText($"{DateTime.Now:HH:mm:ss}  {text}\r\n");
        }
        private void Controls()
        {
            bool idle = running == null;
            view.Apps.Enabled = view.RefreshValue.Enabled = idle;
            view.CancelTrial.Text = "停止本次操作";
            view.CancelTrial.Enabled = !idle;
            view.SaveValue.Enabled = view.Trial.Enabled = idle && current is { CanApply: true };
            view.RestoreValue.Enabled = idle && current is { State: "changed" or "original" };
            view.VerifyEffect.Enabled = idle && current != null && current.State != "conflict";
        }
        private void Summary()
        {
            current = null;
            view.Details.Clear();
            Report(App == "ldplayer" ? "雷电默认实例 → 设置 → 关闭选项。关闭模拟器后读取和修改，下次启动生效。" :
                "抖音 → 通用设置 → 基本设置 → 关闭行为。会移动鼠标并打开设置；请在 45 秒内切回抖音，保持前台并暂停操作。");
            try
            {
                foreach (var app in new[] { "ldplayer", "douyin" })
                    if (PreferenceStore.Load(app) is { } raw)
                    {
                        var receipt = PreferenceReceipt.Decode(raw);
                        Report((app == "ldplayer" ? "雷电" : "抖音") + (receipt.Trial ? "有未完成实验" : "有保存记录") +
                            $"：{Label(receipt.Original)} → {Label(receipt.Target)}。请先刷新核对，勿重复修改。");
                    }
            }
            catch { Report("恢复记录不可读，保留原文件，不自动更改。"); }
            Controls();
        }
        internal void Bind()
        {
            view.Apps.SelectedIndexChanged += (_, _) => Summary();
            view.RefreshValue.Click += (_, _) => Run("read");
            view.SaveValue.Click += (_, _) => Run("save");
            view.RestoreValue.Click += (_, _) => Run("restore");
            view.Trial.Click += (_, _) => Run("trial");
            view.VerifyEffect.Click += (_, _) => Run("effect");
            view.CancelTrial.Click += (_, _) => running?.Cancel();
            view.FormClosing += (_, e) =>
            {
                if (running == null || e.CloseReason != CloseReason.UserClosing) return;
                e.Cancel = true;
                running.Cancel();
                Report("已请求停止；实验仍会尝试恢复，请勿关闭目标程序。");
            };
            Summary();
        }
        private static Mutex Exclusive(string name)
        {
            var lease = new Mutex(false, name, out bool first);
            if (first) return lease;
            lease.Dispose();
            throw new InvalidOperationException();
        }
        private async void Run(string operation)
        {
            if (running != null) return;
            string app = App;
            var preview = current;
            if (operation != "read" && preview == null) return;
            if (operation is "save" or "trial" or "restore")
            {
                string next = operation == "restore" ? preview!.Pending!.Original : preview!.Next;
                string note = operation switch
                {
                    "trial" => "临时更改。请配合点 ×，观察后自动尝试恢复。若中断或目标不可用，请重新打开管理器核对恢复。",
                    "restore" => "核对后恢复原值并结清记录。若已经是原值，只清除匹配的记录。",
                    _ => "保存后持续有效，直到手动更改或恢复。"
                };
                if (MessageBox.Show(view, $"{view.Apps.Text}：{Label(preview!.Current)} → {Label(next)}\r\n{note}",
                    "确认关闭设置", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            }
            using var source = running = new CancellationTokenSource();
            Controls();
            if (operation == "restore") view.CancelTrial.Enabled = false;
            if (preview != null) Report("上次读取：" + Label(preview.Current));
            Report(app == "douyin" ? "请切回抖音基本设置或主窗口，核对时不要操作鼠标。" : "正在核对默认实例，请稍候。");
            var port = new PreferencePort(app, Report, source.Token);
            var session = new PreferenceSession(port);
            try
            {
                current = await Task.Run(() =>
                {
                    using var watcher = app == "douyin" ? Exclusive(@"Global\BTM.NativeWatch") : null;
                    using var desk = app == "douyin" ? Exclusive(CatalogKeep.Lease) : null;
                    switch (operation)
                    {
                        case "read": return session.Read();
                        case "save": return session.Save(preview!, source.Token);
                        case "restore": return session.Restore(preview!);
                        case "effect":
                            if (app == "douyin" && session.Read() != preview) throw new InvalidOperationException();
                            port.Observe(preview!);
                            return preview!;
                        case "trial":
                            PreferencePreview? temporary = null, end = null;
                            string observation = "";
                            session.Experiment(preview!, (changed, _) =>
                            {
                                Report("临时值已回读：" + Label(changed.Current));
                                temporary = changed;
                                observation = port.Observe(changed);
                            }, () =>
                            {
                                port.Recover();
                                view.Invoke(() => view.CancelTrial.Enabled = false);
                                Report(app == "ldplayer" ? "正在恢复，等待模拟器退出。" : "正在恢复，请保持抖音在前台。");
                                if (app == "ldplayer")
                                    for (int i = 0; i < 30; i++)
                                    {
                                        try { port.Read(); break; }
                                        catch { Thread.Sleep(500); }
                                    }
                            }, result => { end = result; Report("原值已恢复并回读。"); }, source.Token);
                            if (PreferenceCourse.ReviewClose(preview!, temporary!, end!, observation).State != "restored-after-observation")
                                throw new InvalidDataException();
                            Report($"实验记录：{Label(preview!.Current)} → {Label(temporary!.Current)} → {Label(end!.Current)}；已核对观察与恢复，待重开验证。");
                            return end!;
                        default: throw new InvalidOperationException();
                    }
                });
                Report((operation == "effect" ? "此前读取：" : "已读当前值：") + Label(current.Current));
                if (current.State == "conflict") Report("安装或设置与记录冲突，未写入。原值：" + Label(current.Pending!.Original));
                else if (current.Pending != null) Report("可恢复至：" + Label(current.Pending.Original));
                if (operation == "trial") Report("临时值已撤回。请重开核对恢复后的行为。");
                else if (operation != "effect") Report("读取不代表已验证实际行为。重新打开后请再次刷新，或选择验证关闭效果。");
                if (current.State == "none" && current.Current != (app == "ldplayer" ? "confirm" : "exit"))
                    Report("此方向仅可查看，没有本轮记录时不反向改写。");
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                current = null;
                Report(e is OperationCanceledException ? "操作已停止。" : "当前状态未知，未确认本次结果。请检查版本、前台窗口与运行状态，退出跟踪后台后重试。");
                try { if (port.Pending() != null) Report("存在未结清的记录，请刷新后核对并恢复。"); }
                catch { Report("无法确认恢复记录，请勿重复修改。"); }
            }
            finally { running = null; Controls(); }
        }
    }
}

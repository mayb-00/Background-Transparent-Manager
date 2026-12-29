using BTM.Core;

namespace BTM.App;

// The modal owns one immutable profile reference, not the desk's live selection.
internal sealed class NativeSettingsDialog : Form
{
    private readonly Label body = new() { AutoSize = true, UseMnemonic = false, Padding = new Padding(4) };
    private readonly FlowLayoutPanel choices = new() { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true };
    private bool reading;

    internal NativeSettingsDialog(OfflineProfile profile)
    {
        Text = profile.Name + " · 原生设置（只读）";
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        AutoScaleMode = AutoScaleMode.Font;
        Font = new Font("Microsoft YaHei UI", 10);
        ClientSize = new Size(620, 425);
        MinimumSize = new Size(430, 320);
        Padding = new Padding(16);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var page = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        page.Controls.Add(body);
        page.ClientSizeChanged += (_, _) => body.MaximumSize = new Size(Math.Max(100,
            page.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 8), 0);
        var back = new Button { Text = "返回", AutoSize = true, Anchor = AnchorStyles.Right, DialogResult = DialogResult.Cancel };
        CancelButton = back;
        layout.Controls.Add(choices, 0, 0);
        layout.Controls.Add(page, 0, 1);
        layout.Controls.Add(back, 0, 2);
        Controls.Add(layout);

        bool reminder = NativePreference.HasReminder(profile);
        string overview = Describe(profile, reminder);
        void ShowText(string text)
        {
            page.AutoScrollPosition = Point.Empty;
            body.Text = text;
            body.AccessibleName = text;
        }
        Button Choice(string label)
        {
            var button = new Button { Text = label, AutoSize = true };
            choices.Controls.Add(button);
            return button;
        }
        async Task Read(Func<string> read)
        {
            if (reading) return;
            reading = true;
            choices.Enabled = false;
            ShowText("正在只读核对…");
            try
            {
                string text = await Task.Run(read);
                if (!IsDisposed && !Disposing) ShowText(text);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                if (!IsDisposed && !Disposing) ShowText("未能完成读取，当前状态未知。请在原应用核对。");
            }
            finally
            {
                reading = false;
                if (!IsDisposed && !Disposing) choices.Enabled = true;
            }
        }
        Choice("设置与恢复").Click += (_, _) => ShowText(overview);
        Choice("核对开机登记").Click += async (_, _) => await Read(() => CatalogLogin.Describe(profile));
        if (reminder)
            Choice("读取营销提醒").Click += async (_, _) => await Read(() => NativePreference.ReminderText(profile));
        if (CatalogNotes.HasHints(profile))
            Choice("查找更多设置").Click += async (_, _) => await Read(() => CatalogNotes.Settings(profile));
        if (CatalogNotes.HasRecord(profile))
            Choice("核对版本与记录").Click += async (_, _) => await Read(() =>
            {
                string note = CatalogNotes.Describe(profile);
                return note.Length == 0 ? "未能核对当前安装与档案，暂不显示记录。" :
                    $"{profile.Name} · 适配版本 {profile.EvidenceVersion}" + note;
            });
        Choice("Lumen").Click += (_, _) =>
        {
            using var light = new LumenDialog(profile.Name);
            light.ShowDialog(this);
        };
        ShowText(overview);
    }

    private static string Describe(OfflineProfile profile, bool reminder)
    {
        string route = profile.Current && profile.ClosePreference is { Route.Length: > 0 } hint
            ? $"历史路径（文件版本 {profile.ReviewedVersion}）：{hint.Route}"
            : "此档案尚无适用的关闭选项路径，请在原应用中核对。";
        return "关闭按钮行为 · 仅提供说明，未读取当前值\n" + route +
            "\n\n开机启动 · 可按需核对 Windows 当前用户登录登记，不代表实际启动。" +
            (reminder ? "\n\n营销提醒 · 可按需读取本机保存值，不代表消息送达。" : "") +
            "\n\n如何恢复\n在原应用调整前先记下原值。恢复时选回原值，保存后重新打开设置核对。" +
            "\n\n见微策略\n如果 × 只是收起到托盘，见微不会把它当作退出。此页不修改设置或启动应用。";
    }
}

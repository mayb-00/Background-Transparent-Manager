using System.Diagnostics;
using BTM.Core;

namespace BTM.App;

// A tray notice must not redirect typing from another application. It can still
// be activated deliberately (mouse or task switcher). Only a button can opt in.
internal sealed class ExitPrompt : Form
{
    private readonly bool corner;
    private readonly Button clean = new() { Text = "已退出，清理组件", AutoSize = true, Enabled = false };
    private bool rememberKeep;
    private CheckedListBox? subset;
    private CheckBox? rememberSelection;
    private readonly TaskCompletionSource<DialogResult> closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Stopwatch visibleFor = new();
    private DialogResult choice = DialogResult.Cancel;
    protected override bool ShowWithoutActivation => corner;
    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            // Form.TopMost can activate a newly shown form. Set WS_EX_TOPMOST at creation
            // instead, without WS_EX_NOACTIVATE (keyboard users can still switch to it).
            if (corner) parameters.ExStyle |= 0x00000008;
            return parameters;
        }
    }

    private ExitPrompt(Form owner, string text, bool tray, bool mayRemember, Instance[]? targets, int? mask, bool offerSelection)
    {
        corner = tray;
        Text = "确认本次退出";
        Font = owner.Font;
        TopMost = !tray;
        ShowInTaskbar = tray;
        StartPosition = tray ? FormStartPosition.Manual : FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12);
        var body = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        var width = LogicalToDeviceUnits(380);
        void Line(string value) => body.Controls.Add(new Label
        {
            AutoSize = true, MaximumSize = new Size(width, 0), Text = value, UseMnemonic = false, Margin = new Padding(3, 3, 3, 6)
        });
        Line(text);
        if (targets is { Length: > 1 })
        {
            Line(mask == null ? "本次清理范围（取消勾选即保留）：" : "已按偏好预选，请再次核对（不勾选即保留）：");
            subset = new CheckedListBox { Width = width, CheckOnClick = true, HorizontalScrollbar = true };
            foreach (var t in targets) subset.Items.Add($"{t.Label} · {t.File} ({t.Pid})", ((mask ?? -1) & (1 << subset.Items.Count)) != 0);
            subset.Height = subset.ItemHeight * Math.Min(targets.Length, 4) + 6;
            body.Controls.Add(subset);
            if (offerSelection)
            {
                rememberSelection = new CheckBox { AutoSize = true, Text = "清理后记住勾选范围，下次仍需确认" };
                body.Controls.Add(rememberSelection);
            }
        }
        if (mayRemember)
        {
            var remember = new CheckBox { AutoSize = true, Text = "以后普通启动遇到相同组件时自动保留，不再询问" };
            body.Controls.Add(remember);
            remember.CheckedChanged += (_, _) => { rememberKeep = remember.Checked; if (rememberSelection != null) rememberSelection.Enabled = !rememberKeep; UpdateAction(); };
            Line("勾选并点“已退出，保留组件”才会记住。可在管家或托盘恢复退出询问。");
        }
        var cancel = new Button { Text = "不确定", AutoSize = true };
        var keep = new Button { Text = "已退出，保留组件", AutoSize = true };
        var actions = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Anchor = AnchorStyles.Right };
        actions.Controls.AddRange([cancel, keep, clean]);
        body.Controls.Add(actions);
        Controls.Add(body);
        AcceptButton = CancelButton = cancel;
        cancel.Click += (_, _) => Close();
        keep.Click += (_, _) => { choice = DialogResult.No; Close(); };
        clean.Click += (_, _) => { if (CanClean) { choice = DialogResult.Yes; Close(); } };
        FormClosed += (_, _) => closed.TrySetResult(choice);
    }

    // Ignore clicks landing on the action as the card appears. No automatic
    // decision follows from expiry, focus loss or the original window closing.
    private bool CanClean => visibleFor.ElapsedMilliseconds >= 700 && !rememberKeep && (subset == null || subset.CheckedItems.Count > 0);
    private void UpdateAction() => clean.Enabled = CanClean;

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (!corner) return;
        var work = Screen.PrimaryScreen?.WorkingArea ?? SystemInformation.WorkingArea;
        int gap = LogicalToDeviceUnits(14);
        Location = new Point(Math.Max(work.Left, work.Right - Width - gap), Math.Max(work.Top, work.Bottom - Height - gap));
    }

    internal static async Task<DialogResult> AskAsync(Form owner, string text, bool tray, Func<bool> cancelled,
        Action shown, Action<bool>? rememberChoice, Instance[]? targets = null, Action<Instance[]>? select = null,
        int? mask = null, Action<int>? saveMask = null)
    {
        if (cancelled()) return DialogResult.Cancel;
        using var prompt = new ExitPrompt(owner, text, tray, rememberChoice != null, targets, mask, saveMask != null);
        Instance[]? chosen = null;
        int? requestedMask = null;
        prompt.FormClosing += (_, _) =>
        {
            if (prompt.choice == DialogResult.Yes && prompt.subset != null)
            {
                var indices = prompt.subset.CheckedIndices.Cast<int>().ToArray();
                chosen = indices.Select(i => targets![i]).ToArray();
                if (prompt.rememberSelection?.Checked == true) requestedMask = indices.Sum(i => 1 << i);
            }
        };
        using var watch = new System.Windows.Forms.Timer { Interval = 100 };
        watch.Tick += (_, _) =>
        {
            if (cancelled()) prompt.Close();
            else prompt.UpdateAction();
        };
        prompt.FormClosed += (_, _) => watch.Stop();
        prompt.Shown += (_, _) => { prompt.visibleFor.Start(); shown(); watch.Start(); };
        if (tray) prompt.Show();
        else { prompt.ShowDialog(owner); prompt.closed.TrySetResult(DialogResult.Cancel); }
        var answer = await prompt.closed.Task;
        watch.Stop();
        if (cancelled()) return DialogResult.Cancel;
        if (answer == DialogResult.Yes && prompt.subset != null)
        {
            if (chosen is not { Length: > 0 } || select == null) return DialogResult.Cancel;
            select(chosen);
            if (requestedMask is int requested) saveMask?.Invoke(requested);
        }
        if (answer == DialogResult.No) rememberChoice?.Invoke(prompt.rememberKeep);
        return answer;
    }
}

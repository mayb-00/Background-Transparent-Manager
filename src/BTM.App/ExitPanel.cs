namespace BTM.App;

internal sealed class ExitPanel : Form
{
    private readonly Func<string> readMode;
    private readonly Action<string> change;
    private readonly Func<CancellationToken, IProgress<string>, Task<string>> request;
    private readonly Label state = new() { AutoSize = true };
    private readonly Button enable = new() { AutoSize = true, Text = "启用预演…" };
    private readonly Button pause = new() { AutoSize = true, Text = "暂停" };
    private readonly Button resume = new() { AutoSize = true, Text = "恢复" };
    private readonly Button revoke = new() { AutoSize = true, Text = "撤销选择" };
    private readonly Button start = new() { AutoSize = true, Text = "请求一次原生关窗…" };
    private readonly Button cancel = new() { AutoSize = true, Text = "取消本次请求" };
    private readonly TextBox report = new()
    {
        Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
        AccessibleName = "本次请求进度与回执"
    };
    private CancellationTokenSource? pending;
    private bool closed;

    internal ExitPanel(Func<string> readMode, Action<string> change,
        Func<CancellationToken, IProgress<string>, Task<string>> request)
    {
        this.readMode = readMode;
        this.change = change;
        this.request = request;
        Text = "抖音·退出后彻底清理（预演）";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12);
        var body = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        int width = LogicalToDeviceUnits(480);
        void Explain(string text) => body.Controls.Add(new Label
        {
            AutoSize = true, MaximumSize = new Size(width, 0), Text = text, Margin = new Padding(3, 4, 3, 8)
        });
        void Row(params Button[] buttons)
        {
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            row.Controls.AddRange(buttons);
            body.Controls.Add(row);
        }

        Explain("抖音可能真的退出，请先保存工作。本构建仅在你单击请求并最终确认后发送一次原生关窗请求，不结束残留进程。\r\n保存的选择只适用于预演，不授权今后实际清理。");
        body.Controls.Add(state);
        Row(enable, pause, resume, revoke);
        Explain("1. 请先完全退出抖音，再单击下方请求。系统会先检查是否为空基线，不接受旧实例。\r\n2. 等提示检查通过后，再自行启动抖音。等待期间可取消。\r\n3. 准备好退出时，再在关窗确认框中确认。已发出的关窗请求无法撤回。");
        Row(start, cancel);
        report.Size = new Size(width, LogicalToDeviceUnits(86));
        body.Controls.Add(report);
        Controls.Add(body);

        enable.Click += (_, _) =>
        {
            if (MessageBox.Show(this, "是否保存选择并启用抖音退出预演？\r\n启用不会直接关窗。另行请求并确认后，抖音可能实际退出。此选择不授权今后实际清理。",
                "确认启用预演", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) == DialogResult.Yes && !closed)
                SetMode("Enabled");
        };
        pause.Click += (_, _) => SetMode("Paused");
        resume.Click += (_, _) => SetMode("Enabled");
        revoke.Click += (_, _) => SetMode("Off");
        start.Click += async (_, _) => await RequestAsync();
        cancel.Click += (_, _) => CancelRequest();
        RefreshMode();
    }

    private string RefreshMode()
    {
        string mode;
        try { mode = readMode(); }
        catch (Exception) { mode = string.Empty; }
        state.Text = mode switch
        {
            "Off" => "预演：未启用",
            "Enabled" => "预演：已启用",
            "Paused" => "预演：已暂停",
            _ => "预演：无法核实状态，请重新打开面板。"
        };
        enable.Enabled = mode == "Off" && pending == null;
        pause.Enabled = mode == "Enabled";
        resume.Enabled = mode == "Paused" && pending == null;
        revoke.Enabled = mode is "Enabled" or "Paused";
        start.Enabled = mode == "Enabled" && pending == null;
        cancel.Enabled = pending is { IsCancellationRequested: false };
        return mode;
    }

    private void SetMode(string target)
    {
        if (target != "Enabled") CancelRequest();
        try { change(target); }
        catch (Exception) { report.Text = "更改预演选择失败，请核对当前状态。"; }
        RefreshMode();
    }

    private void CancelRequest()
    {
        if (pending is not { IsCancellationRequested: false } source) return;
        if (!closed)
        {
            cancel.Enabled = false;
            report.Text = "已请求取消。已发出的关窗请求无法撤回。";
        }
        source.Cancel();
    }

    private async Task RequestAsync()
    {
        if (closed || pending != null || RefreshMode() != "Enabled") return;
        using var source = new CancellationTokenSource();
        pending = source;
        start.Enabled = false;
        cancel.Enabled = true;
        report.Text = "正在检查空基线，请暂时不要启动抖音。";
        bool Current() => !closed && pending == source && !source.IsCancellationRequested;
        var progress = new Progress<string>(message =>
        {
            if (Current()) report.Text = message;
        });
        try
        {
            string receipt = await request(source.Token, progress);
            if (Current()) report.Text = receipt;
        }
        catch (OperationCanceledException)
        {
            if (Current()) report.Text = "本次请求已取消。";
        }
        catch (Exception)
        {
            if (Current()) report.Text = "本次请求失败，请自行核实抖音是否已退出。";
        }
        finally
        {
            // 取消后仍等主控返回，避免两个请求同时等待启动或确认。
            pending = null;
            if (!closed) RefreshMode();
        }
    }

    private void StopRequests()
    {
        closed = true;
        CancelRequest();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        StopRequests();
        base.OnFormClosing(e);
        if (e.Cancel)
        {
            closed = false;
            RefreshMode();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) StopRequests();
        base.Dispose(disposing);
    }
}

namespace BTM.App;

internal sealed class LifeTray : IDisposable
{
    internal const string ShowEvent = @"Local\BTM.LifeDesk.Show";
    private readonly Form view;
    private readonly EventWaitHandle? signal;
    private readonly System.Windows.Forms.Timer? timer;
    private readonly ContextMenuStrip? menu;
    private readonly NotifyIcon? tray;
    private bool exiting, disposed;
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool IsWindowEnabled(nint window);
    private bool Available => view.IsHandleCreated && view.Enabled && IsWindowEnabled(view.Handle);

    internal LifeTray(Form view, bool hidden, EventWaitHandle request)
    {
        this.view = view;
        try
        {
            signal = request;
            menu = new ContextMenuStrip();
            menu.Items.Add("显示见微", null, Show);
            menu.Items.Add("退出见微", null, Exit);
            tray = new NotifyIcon();
            tray.Icon = view.Icon ?? SystemIcons.Application;
            tray.Text = "见微";
            tray.ContextMenuStrip = menu;
            tray.DoubleClick += Show;
            tray.Visible = true;
            timer = new System.Windows.Forms.Timer { Interval = 250 };
            timer.Tick += Poll;
            timer.Start();
            view.FormClosing += Closing;
            if (hidden) view.Shown += HideOnShown;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { Dispose(); }
    }

    internal void Quit() => Exit(null, EventArgs.Empty);

    private void Poll(object? sender, EventArgs e)
    {
        if (disposed || exiting) return;
        try
        {
            if (Available && signal!.WaitOne(0)) Show(sender, e);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { FailOpen(); }
    }

    private void Show(object? sender, EventArgs e)
    {
        if (disposed || exiting || view.IsDisposed || view.Disposing) return;
        if (!Available) { signal?.Set(); return; }
        view.Shown -= HideOnShown;
        if (!view.Visible) view.Show();
        if (view.WindowState == FormWindowState.Minimized) view.WindowState = FormWindowState.Normal;
        view.Activate();
    }

    private void Exit(object? sender, EventArgs e)
    {
        if (exiting || view.IsDisposed) return;
        if (!Available)
        {
            MessageBox.Show("请先完成或取消当前对话框，再退出见微。", "见微");
            return;
        }
        exiting = true;
        try { view.Close(); }
        finally { exiting = false; }
    }

    private void HideOnShown(object? sender, EventArgs e)
    {
        view.Shown -= HideOnShown;
        Hide();
    }

    private bool Hide()
    {
        if (disposed || exiting || tray?.Visible != true) return false;
        try { view.Hide(); return true; }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            FailOpen();
            return false;
        }
    }

    private void Closing(object? sender, FormClosingEventArgs e)
    {
        if (!e.Cancel && e.CloseReason == CloseReason.UserClosing && Hide()) e.Cancel = true;
    }

    private void FailOpen()
    {
        Dispose();
        if (!view.IsDisposed && !view.Disposing && !view.Visible) view.Show();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        view.Shown -= HideOnShown;
        view.FormClosing -= Closing;
        timer?.Dispose();
        tray?.Dispose();
        menu?.Dispose();
    }
}

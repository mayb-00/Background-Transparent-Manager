using BTM.Core;
using System.Diagnostics;

namespace BTM.App;

internal sealed partial class HomeForm : Form
{
    private readonly bool demo;
    private readonly CancellationTokenSource lifetime = new();
    private readonly System.Windows.Forms.Timer resize = new() { Interval = 120 };
    private HomeItem[] items = [];
    private HomeItem? reading;
    private string? selected;
    private int page, offset;
    private bool loading, configuring, closed, failed, components;
    private string filter = "", freshness = "准备检查";
    private Form? detail;
    private StudyCenter? center;

    internal HomeForm(bool example)
    {
        demo = example;
        Text = $"见微   /   后台透明管家   {typeof(HomeForm).Assembly.GetName().Version?.ToString(3)}" + (demo ? "   ·   离线演示" : "");
        Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = KeyPreview = AutoScroll = true;
        BackColor = Canvas;
        Controls.AddRange([body, rail]);
        var work = Screen.PrimaryScreen?.WorkingArea ?? SystemInformation.WorkingArea;
        MinimumSize = new(Math.Min(Px(848), work.Width), Math.Min(Px(602), work.Height));
        Size = new(Math.Min(Px(1220), work.Width), Math.Min(Px(828), work.Height));
        Shown += async (_, _) => await Reload();
        resize.Tick += (_, _) => { resize.Stop(); Draw(); };
        SizeChanged += (_, _) => { if (WindowState != FormWindowState.Minimized) { resize.Stop(); resize.Start(); } };
        DpiChanged += (_, _) => resize.Start();
        KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.F5) { e.Handled = true; await Reload(); }
            if (e.Control && e.KeyCode == Keys.M) { e.Handled = true; OpenCenter(null); }
            if (e.KeyCode == Keys.Escape && reading != null) { e.SuppressKeyPress = true; Back(); }
        };
        FormClosing += (_, e) =>
        {
            if (detail is { IsDisposed: false })
            {
                detail.Close();
                if (!detail.IsDisposed) { e.Cancel = true; return; }
            }
            if (center is { IsDisposed: false }) center.Close();
        };
        Disposed += (_, _) =>
        {
            if (closed) return;
            closed = true;
            lifetime.Cancel(); resize.Dispose(); tips.Dispose();
            foreach (var f in fonts.Values) f.Dispose();
            seed.Dispose(); ginkgo.Dispose(); lifetime.Dispose();
        };
    }

    private async Task Reload()
    {
        if (loading || IsDisposed) return;
        loading = true; failed = false; freshness = "正在核对…"; Draw();
        var token = lifetime.Token;
        try
        {
            var data = await Task.Run(() => HomeData.Read(demo, token), token);
            if (IsDisposed) return;
            items = data;
            if (reading != null) reading = items.FirstOrDefault(t => t.Key == reading.Key);
            freshness = demo ? "模拟数据 · 未扫描本机" : $"{DateTime.Now:HH:mm:ss} 快照 · F5 更新";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            failed = true; items = []; reading = null; freshness = "读取失败 · 请重新检查";
        }
        finally { loading = false; if (!IsDisposed) Draw(); }
    }

    private void Go(int index) { page = index; offset = 0; filter = ""; reading = null; Draw(); }
    private void Back() { reading = null; components = false; Draw(); }
    private async Task Configure(LabProfile profile)
    {
        if (configuring) return;
        configuring = true;
        try { await QuietPlan.Configure(this, profile); }
        catch (Exception e) when (e is not OutOfMemoryException) { if (!IsDisposed) Warn(e is InvalidOperationException ? e.Message : "无法核验本机条件，未开启安静模式。"); }
        finally { configuring = false; if (!IsDisposed) await Reload(); }
    }
    private void Warn(string text) => MessageBox.Show(this, text, "后台透明管家", MessageBoxButtons.OK, MessageBoxIcon.Information);
    private static bool HasRule() => File.Exists(Path.Combine(AppContext.BaseDirectory, "rules", "app.json"));
    private void Launch(HomeItem item)
    {
        if (demo || !item.Native || item.Dashboard?.CanLaunch != true || LabProfile.Current is not { Host: not null, LaunchId: string id } ||
            Environment.ProcessPath is not string path || !Path.GetFileName(path).Equals("BTM.exe", StringComparison.OrdinalIgnoreCase)) return;
        using var process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory, ArgumentList = { "--launch", id } });
        if (process == null) throw new InvalidOperationException();
        freshness = "已提交 · 请查看托盘";
        items = items.Select(entry => entry == item ? entry with { Dashboard = entry.Dashboard! with { CanLaunch = false } } : entry).ToArray();
        Draw();
    }
    private void OpenDetails() => OpenDetails(null);
    private void OpenDetails(Rule? rule)
    {
        if (detail is { IsDisposed: false })
        {
            if (detail.WindowState == FormWindowState.Minimized) detail.WindowState = FormWindowState.Normal;
            detail.Activate();
            if (rule != null) Warn("已打开详情，请从其中的「切换应用」加载新规则。");
            return;
        }
        detail = new MainForm(demo, rule);
        detail.FormClosed += async (_, _) => { if (!IsDisposed) await Reload(); };
        detail.Show(this);
    }
    private void OpenCenter(HomeItem? item, bool observe = false)
    {
        if (demo && item == null) observe = false;
        if (center is { IsDisposed: false })
        {
            if (center.WindowState == FormWindowState.Minimized) center.WindowState = FormWindowState.Normal;
            center.Activate();
            if (item != null) center.FocusCard(item.Key);
            if (observe && !demo) Warn("应用中心已经打开。为避免打断原有观察，请在其中勾选目标并从「观察」开始抽样。");
            return;
        }
        center = new StudyCenter(demo);
        if (item != null) center.ChooseTarget(item.Card?.Key, observe);
        else if (observe) center.StartWatching();
        center.FormClosed += async (_, _) => { if (!IsDisposed) await Reload(); };
        center.Show(this);
    }
}

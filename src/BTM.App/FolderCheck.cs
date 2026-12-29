using BTM.Core;
using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;
using System.Text;

namespace BTM.App;

internal static partial class CatalogRuntime
{
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessTimes(SafeProcessHandle process, out long created, out long exit, out long kernel, out long user);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint QueryDosDeviceW(string drive, StringBuilder target, int capacity);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle file, StringBuilder path, uint size, uint flags);

    internal static FolderObservation CheckFolder(string selected, CancellationToken token)
    {
        if (selected.Length is < 8 or > 1024 || !char.IsAsciiLetter(selected[0]) || selected[1..3] != ":\\" ||
            !selected.EndsWith(".exe", Eq) || selected.IndexOf(':', 2) != -1 || selected.Contains('/') ||
            selected != Path.GetFullPath(selected) || selected.Any(char.IsControl) ||
            new DriveInfo(selected[..3]).DriveType != DriveType.Fixed) throw new InvalidDataException();
        selected = char.ToUpperInvariant(selected[0]) + selected[1..];
        var device = new StringBuilder(2048);
        const string volume = @"\Device\HarddiskVolume";
        if (QueryDosDeviceW(selected[..2], device, device.Capacity) == 0 ||
            !device.ToString().StartsWith(volume, StringComparison.Ordinal) || device.Length <= volume.Length ||
            !device.ToString()[volume.Length..].All(char.IsAsciiDigit)) throw new InvalidDataException();
        var root = Path.GetDirectoryName(selected)!;
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (root.Length <= 3 || root.Equals(windows, Eq) || root.StartsWith(windows + "\\", Eq)) throw new InvalidDataException();
        var dir = selected[..3];
        foreach (string part in root[3..].Split('\\'))
        {
            if (part.TrimEnd(' ', '.') != part || string.IsNullOrWhiteSpace(part)) throw new InvalidDataException();
            dir = Path.Combine(dir, part);
            if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException();
        }
        if ((File.GetAttributes(selected) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            throw new InvalidDataException();
        using var pinned = File.OpenHandle(selected, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var canonical = new StringBuilder(2048);
        uint sizeRead = GetFinalPathNameByHandleW(pinned, canonical, 2048, 0);
        if (sizeRead is 0 or >= 2048 || canonical.ToString() != @"\\?\" + selected) throw new InvalidDataException();
        var paths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int visited = 0;
        foreach (var file in Directory.EnumerateFileSystemEntries(root))
        {
            token.ThrowIfCancellationRequested();
            if (++visited > 2048) throw new InvalidDataException();
            if (!file.EndsWith(".exe", Eq)) continue;
            if ((File.GetAttributes(file) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0 || paths.Count >= 256)
                throw new InvalidDataException();
            paths.Add(Path.GetFileName(file), file);
        }
        string name = Path.GetFileName(selected);
        if (!paths.TryGetValue(name, out var exact) || exact != selected) throw new InvalidDataException();
        var stamp = new FileInfo(exact);
        var anchor = string.Join('|', paths.Values.Order(StringComparer.Ordinal)) + $"|{stamp.Length}|{stamp.LastWriteTimeUtc.Ticks}";
        var matches = new List<FolderMember>();
        int unavailable = 0;
        foreach (var (id, leaf) in StudyDiscovery.MatchingNames(paths.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase), token))
        {
            token.ThrowIfCancellationRequested();
            using var handle = OpenProcess(0x1000, false, id);
            int size = 2048;
            var path = new StringBuilder(size);
            if (handle.IsInvalid || !QueryFullProcessImageName(handle, 0, path, ref size) ||
                !GetProcessTimes(handle, out long created, out long exit, out _, out _) || exit != 0 || created <= 0)
            {
                unavailable++;
                continue;
            }
            if (paths[leaf] == path.ToString()) matches.Add(new(Path.GetFileName(paths[leaf]), id, created));
            else if (paths[leaf].Equals(path.ToString(), Eq)) unavailable++;
        }
        return new(anchor, Path.GetFileName(exact), matches, unavailable);
    }
}

internal sealed class FolderCheck : Form
{
    private readonly TextBox file = new() { Dock = DockStyle.Fill, AccessibleName = "本机主程序路径", MaxLength = 1024 };
    private readonly TextBox info = new() { Dock = DockStyle.Fill, ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical,
        AccessibleName = "同目录后台核对结果", Text = "先选本机已安装程序的 .exe，再核对一次。可自行从原应用退出，然后再次核对。\r\n不会运行所选文件，也不会结束进程。结果仅保留在本窗口。" };
    private readonly Button scan = new() { Text = "核对后台", AutoSize = true };
    private readonly Button browse = new() { Text = "选择程序…", AutoSize = true };
    private readonly CancellationTokenSource lifetime = new();
    private FolderObservation? first;

    internal FolderCheck()
    {
        Text = "Lumen · 核对同目录后台";
        Font = new Font("Microsoft YaHei UI", 10);
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(600, 355);
        MinimumSize = new Size(460, 295);
        Padding = new Padding(16);
        ShowInTaskbar = false;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var actions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        var close = new Button { Text = "返回", AutoSize = true, DialogResult = DialogResult.Cancel };
        actions.Controls.AddRange([browse, scan, close]);
        CancelButton = close;
        layout.Controls.Add(file, 0, 0);
        layout.Controls.Add(actions, 0, 1);
        layout.Controls.Add(info, 0, 2);
        Controls.Add(layout);
        Disposed += (_, _) => { lifetime.Cancel(); lifetime.Dispose(); };
        file.TextChanged += (_, _) => { first = null; scan.Text = "核对后台"; info.Text = "只核对本地安装目录，不执行文件。"; };
        browse.Click += (_, _) =>
        {
            using var picker = new OpenFileDialog { Filter = "已安装的主程序|*.exe", CheckFileExists = true,
                AddToRecent = false, DereferenceLinks = false, RestoreDirectory = true };
            if (picker.ShowDialog(this) == DialogResult.OK) file.Text = picker.FileName;
        };
        scan.Click += async (_, _) => await Scan();
    }

    private async Task Scan()
    {
        if (!scan.Enabled) return;
        var input = file.Text;
        file.Enabled = scan.Enabled = browse.Enabled = false;
        info.Text = "正在核对…";
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        stop.CancelAfter(TimeSpan.FromSeconds(8));
        var token = stop.Token;
        try
        {
            var current = await Task.Run(() => CatalogRuntime.CheckFolder(input, token), token).WaitAsync(token);
            if (IsDisposed || Disposing || input != file.Text) return;
            info.Text = current.Describe(first);
            first ??= current;
            scan.Text = "与首次比较";
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            if (IsDisposed || Disposing) return;
            first = null;
            scan.Text = "核对后台";
            info.Text = "未完成核对，已清除比较基线。请检查本机安装目录、文件或权限是否发生变化。不支持系统目录、链接或网络路径。";
        }
        finally
        {
            if (!IsDisposed && !Disposing) file.Enabled = scan.Enabled = browse.Enabled = true;
        }
    }
}

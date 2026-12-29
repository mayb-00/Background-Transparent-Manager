using BTM.Core;
using Microsoft.Win32.SafeHandles;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BTM.App;

internal static partial class NativePreference
{
    // Trusted build input, never a runtime path from a CLI argument or a discovered installation.
    private sealed record Card(string Name, string Scope, string Route, string Root, string Image,
        string Version, string Publisher, string Digest, string Config, string Key, int Confirm, int Direct,
        RhythmCard? Rhythm = null, EditCard? Editor = null, ReminderCard? Reminder = null);
    private sealed record RhythmCard(string Log, string Marker, string Image, string Digest, string? Check = null);

    private static Card? Load()
    {
        try
        {
            using var stream = typeof(NativePreference).Assembly.GetManifestResourceStream("BTM.Close.card");
            if (stream == null || stream.Length > 4096) return null;
            return JsonSerializer.Deserialize<Card>(stream, new JsonSerializerOptions
            {
                RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true,
                UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, AllowDuplicateProperties = false
            });
        }
        catch (JsonException) { return null; }
    }

    private static readonly Card? Profile = Load();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle file, StringBuilder path, uint size, uint flags);

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInfoNative
    {
        public uint Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME Created, Accessed, Written;
        public uint Volume, High, Low, Links, IndexHigh, IndexLow;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out FileInfoNative info);

    private static FileStream Open(Card card, string relative, int max, bool exclusive = false) =>
        OpenLocal(card.Root, relative, max, exclusive);

    private static FileStream OpenLocal(string root, string relative, int max, bool exclusive = false)
    {
        if (!Path.IsPathFullyQualified(root) || !char.IsAsciiLetter(root[0]) || root[1..3] != @":\" ||
            new DriveInfo(root[..3]).DriveType != DriveType.Fixed || Path.GetFullPath(root) != root ||
            relative.Split('\\').Any(part => part is "" or "." or ".." || part.EndsWith('.') ||
                part.EndsWith(' ') || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)) throw new IOException();
        string path = Path.Combine(root, relative);
        for (string? current = path; current != null; current = Path.GetDirectoryName(current))
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) throw new IOException();
        var file = exclusive ? File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)
            : File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            var final = new StringBuilder(1024);
            uint length = GetFinalPathNameByHandleW(file.SafeFileHandle, final, 1024, 0);
            if (length is 0 or >= 1024 || !string.Equals(final.ToString(), @"\\?\" + path, StringComparison.Ordinal) ||
                !GetFileInformationByHandle(file.SafeFileHandle, out var info) || info.Links != 1 ||
                file.Length < 1 || file.Length > max) throw new IOException();
            return file;
        }
        catch { file.Dispose(); throw; }
    }

    private static CloseMode Read(Card card)
    {
        try
        {
            using var image = Open(card, card.Image, 1 << 30);
            if (Convert.ToHexString(SHA256.HashData(image)) != card.Digest ||
                FileVersionInfo.GetVersionInfo(image.Name).FileVersion != card.Version ||
                !WindowsApi.SignedBy(image.Name, card.Publisher)) return CloseMode.Unknown;
            using var config = Open(card, card.Config, SavedClose.MaxBytes);
            byte[] bytes = new byte[checked((int)config.Length)];
            try
            {
                config.ReadExactly(bytes);
                return SavedClose.Decode(bytes, card.Key, card.Confirm, card.Direct);
            }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return CloseMode.Unknown; }
    }

    private static ComponentRhythm? ReadRhythm(Card card, RhythmCard rule)
    {
        try
        {
            if (Read(card) == CloseMode.Unknown || !rule.Log.EndsWith(".log", StringComparison.Ordinal)) return null;
            using var image = Open(card, rule.Image, 1 << 30);
            if (Convert.ToHexString(SHA256.HashData(image)) != rule.Digest ||
                !WindowsApi.SignedBy(image.Name, card.Publisher)) return null;
            using var log = Open(card, rule.Log, ComponentRhythm.MaxBytes);
            byte[] data = new byte[checked((int)log.Length)];
            try
            {
                log.ReadExactly(data);
                return ComponentRhythm.Measure(data, rule.Marker, rule.Check);
            }
            finally { CryptographicOperations.ZeroMemory(data); }
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return null; }
    }

    internal static int Report()
    {
        var mode = Profile is { } card ? Read(card) : CloseMode.Unknown;
        Console.WriteLine(JsonSerializer.Serialize(new { Mode = mode.ToString(), ActionAuthorized = false }));
        return mode == CloseMode.Unknown ? 1 : 0;
    }

    internal static void AddTo(FlowLayoutPanel commands)
    {
        if (Profile is not { } card) return;
        if (card.Rhythm is { } rule)
        {
            var rhythm = new Button { Text = card.Name + " · 查看推广组件记录…", AutoSize = true };
            commands.Controls.Add(rhythm);
            rhythm.Click += async (_, _) =>
            {
                if (rhythm.FindForm() is not { Visible: true } parent || MessageBox.Show(parent,
                    "只在本机读取此应用的推广组件日志，统计入口间隔和检查标记。不会保存或上传日志。继续吗？",
                    card.Name + " · 读取范围", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                    MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                rhythm.Enabled = false;
                try
                {
                    var result = await Task.Run(() => ReadRhythm(card, rule));
                    if (rhythm.IsDisposed || !parent.Visible) return;
                    string description = result == null ? "记录不足、版本不符或读取受限，无法判断。" :
                        $"读到 {result.Starts} 条入口记录，{result.Intervals} 个相邻间隔中有 {result.NearHalfHour} 个接近 30 分钟（相差不超过 2 秒）。\n" +
                        (result.Regular ? "这些间隔都符合上述范围，不区分进程实例。" : "这段日志不足以确认稳定的半小时规律。");
                    if (result?.SingleSkipBlocks is int skips)
                        description += $"\n\n按入口分段，{skips} 段恰有一条指定检查记录且含「not show」字样。其余 {result.Starts - skips} 段不作推断。";
                    MessageBox.Show(parent, description + "\n\n入口记录不是广告展示次数。不能据此判断弹窗、启动来源或下次出现时间。未更改任何设置。",
                        card.Name + " · 推广组件记录", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                finally { if (!rhythm.IsDisposed) rhythm.Enabled = true; }
            };
        }
        var button = new Button { Text = card.Name + " · 调整关闭设置…", AutoSize = true };
        commands.Controls.Add(button);
        button.Click += async (_, _) =>
        {
            button.Enabled = false;
            try
            {
                var mode = await Task.Run(() => Read(card));
                if (button.IsDisposed || button.FindForm() is not { Visible: true } owner) return;
                using var dialog = new Form
                {
                    Text = card.Name + " · 关闭设置向导", StartPosition = FormStartPosition.CenterParent,
                    ClientSize = new Size(510, card.Editor == null ? 320 : 390), MinimizeBox = false, MaximizeBox = false,
                    FormBorderStyle = FormBorderStyle.FixedDialog, AutoScaleMode = AutoScaleMode.Font,
                    AutoScaleDimensions = new SizeF(7, 15)
                };
                var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1, AutoScroll = true };
                dialog.Controls.Add(layout);
                Label Line(string text)
                {
                    var label = new Label { AutoSize = true, Text = text, Margin = new Padding(4, 6, 4, 6), UseMnemonic = false };
                    layout.Controls.Add(label);
                    return label;
                }
                Line($"{card.Scope} · 适配版本 {card.Version}\n{card.Route}");
                var values = Line("");
                var hint = Line("");
                Line(card.Editor == null
                    ? "请在原应用中选择并保存，再点下方复查。\n见微只读保存值，不代改，不判断运行效果。\n初值仅在此窗口保留，关闭向导不会撤销设置。"
                    : "可在原应用中选择并保存，或退出应用后由见微修改。\n本次初值仅供对照；还原以首次修改前的记录为准。\n关闭向导不会撤销设置。");
                var check = new Button { Text = "复查保存值", AutoSize = true };
                layout.Controls.Add(check);
                var guide = new CloseGuide();
                if (card.Editor != null) AddEditor(layout, dialog, card, check);
                static string NameOf(CloseMode value) => value switch
                {
                    CloseMode.Confirm => "弹窗确认", CloseMode.Direct => "直接退出", _ => "未确认"
                };
                void ShowReading(CloseMode value)
                {
                    var reading = guide.Observe(value);
                    values.Text = $"本次初值：{NameOf(guide.Initial)}　最近读到：{NameOf(value)}";
                    if (card.Editor != null)
                    {
                        hint.Text = value == CloseMode.Unknown
                            ? "保存值未核实。请在原应用中核对。"
                            : "保存值不代表实际运行效果。\n要查看原值和还原状态，请点「核对恢复记录…」。";
                        return;
                    }
                    hint.Text = reading switch
                    {
                        GuideReading.Initial => $"如需改变，另一选项为「{NameOf(guide.Alternative)}」。",
                        GuideReading.Alternative => $"已读到不同的保存值。\n如需还原，选回「{NameOf(guide.Initial)}」并保存，再复查。",
                        GuideReading.BackAtInitial => "保存值已回到本次初值。",
                        _ => "无法核实。请核对版本与设置，暂不判断变更。"
                    };
                }
                ShowReading(mode);
                check.Click += async (_, _) =>
                {
                    check.Enabled = false;
                    hint.Text = "正在重新核对…";
                    var current = await Task.Run(() => Read(card));
                    if (dialog.IsDisposed || !dialog.Visible) return;
                    ShowReading(current);
                    check.Enabled = true;
                };
                dialog.ShowDialog(owner);
            }
            finally { if (!button.IsDisposed) button.Enabled = true; }
        };
    }
}

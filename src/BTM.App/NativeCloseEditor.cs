using BTM.Core;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;

namespace BTM.App;

internal static partial class NativePreference
{
    // Only a separately reviewed, local build can opt in. No CLI or model-supplied targets.
    private sealed record EditCard(string[] MustBeClosed, string Slot);
    private sealed record Change(CloseEdit Edit, bool Restore, bool NewReceipt);
    private sealed class ReceiptMismatch : Exception { }
    private sealed class RunningInstance : Exception { }

    private static string ModeLabel(CloseMode mode) => mode switch
    {
        CloseMode.Confirm => "弹窗确认", CloseMode.Direct => "直接退出", _ => "未核实"
    };

    private static void RequireClosed(Card card)
    {
        using var user = WindowsIdentity.GetCurrent();
        if (new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator) ||
            card.Editor is not { MustBeClosed.Length: > 0 and <= 12 } options ||
            !options.MustBeClosed.Contains(Path.GetFileNameWithoutExtension(card.Image), StringComparer.OrdinalIgnoreCase) ||
            !Guid.TryParseExact(options.Slot, "N", out _) || card.Confirm != 0 || card.Direct != 1)
            throw new InvalidOperationException();
        foreach (string name in options.MustBeClosed)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Length > 80 || name.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')))
                throw new InvalidDataException();
            var processes = Process.GetProcessesByName(name);
            foreach (var process in processes) process.Dispose();
            if (processes.Length != 0) throw new RunningInstance();
        }
    }

    private static string ReceiptPath(Card card, bool create)
    {
        string folder = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!Path.IsPathFullyQualified(folder) || !char.IsAsciiLetter(folder[0]) || folder[1..3] != @":\" ||
            new DriveInfo(folder[..3]).DriveType != DriveType.Fixed) throw new IOException();
        for (string? dir = folder; dir != null; dir = Path.GetDirectoryName(dir))
            if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) throw new IOException();
        folder = Path.Combine(folder, "BTM-CloseReceipts");
        if (create) Directory.CreateDirectory(folder);
        try
        {
            if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0) throw new IOException();
        }
        catch (DirectoryNotFoundException) when (!create) { }
        catch (FileNotFoundException) when (!create) { }
        return Path.Combine(folder, card.Editor!.Slot + ".json");
    }

    private static void VerifyReceiptFile(FileStream file, string path)
    {
        var final = new System.Text.StringBuilder(1024);
        uint size = GetFinalPathNameByHandleW(file.SafeFileHandle, final, 1024, 0);
        if (size is 0 or >= 1024 || final.ToString() != @"\\?\" + path ||
            !GetFileInformationByHandle(file.SafeFileHandle, out var info) || info.Links != 1)
            throw new IOException();
    }

    private static CloseEdit ReadReceipt(FileStream file, string path)
    {
        VerifyReceiptFile(file, path);
        if (file.Length is < 1 or > 2048) throw new IOException();
        var bytes = new byte[checked((int)file.Length)];
        file.ReadExactly(bytes);
        var result = JsonSerializer.Deserialize<CloseEdit>(bytes) ?? throw new InvalidDataException();
        if (!bytes.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(result))) throw new InvalidDataException();
        return result;
    }

    private static CloseEdit? LoadReceipt(string path)
    {
        try
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new IOException();
            using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return ReadReceipt(file, path);
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    private sealed class EditAttempt
    {
        internal bool EnteredCommit { get; set; }
        internal Action? EnteringWrite { get; init; }
    }

    private static Change CheckChange(Card card, Change? approved, long since, EditAttempt? attempt = null)
    {
        RequireClosed(card);
        using var lease = new Mutex(false, CatalogKeep.Lease, out bool first);
        if (!first) throw new InvalidOperationException();
        using var image = Open(card, card.Image, 1 << 30);
        if (Convert.ToHexString(SHA256.HashData(image)) != card.Digest ||
            FileVersionInfo.GetVersionInfo(image.Name).FileVersion != card.Version ||
            !WindowsApi.SignedBy(image.Name, card.Publisher)) throw new InvalidOperationException();
        using var file = Open(card, card.Config, SavedClose.MaxBytes, exclusive: approved != null);
        if (!GetFileInformationByHandle(file.SafeFileHandle, out var info) || (info.IndexLow | info.IndexHigh) == 0 ||
            (info.Attributes & (uint)(FileAttributes.Encrypted | FileAttributes.SparseFile | FileAttributes.Offline |
                FileAttributes.Compressed | FileAttributes.ReadOnly)) != 0) throw new IOException();
        string binding = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            card.Root, card.Image, card.Version, card.Digest, card.Config, card.Key, card.Editor,
            info.Volume, info.IndexHigh, info.IndexLow, info.Created.dwHighDateTime, info.Created.dwLowDateTime
        })));
        var bytes = new byte[checked((int)file.Length)];
        try
        {
            file.ReadExactly(bytes);
            string path = ReceiptPath(card, false);
            var stored = LoadReceipt(path);
            var edit = stored ?? CloseEdit.Prepare(bytes, card.Key, binding, SavedClose.Decode(bytes, card.Key, 0, 1));
            var state = edit.Inspect(bytes, card.Key, binding);
            if (state == SettingReturn.Conflict) throw new ReceiptMismatch();
            var change = new Change(edit, state == SettingReturn.Changed, stored == null);
            if (approved == null) return change;
            if (attempt == null || attempt.EnteredCommit || change != approved ||
                !DeskApproval.InTime(Environment.TickCount64 - since)) throw new InvalidOperationException();
            if (stored == null)
            {
                if (ReceiptPath(card, true) != path) throw new IOException();
                string temp = path + ".pending-" + Guid.NewGuid().ToString("N");
                using (var output = File.Open(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    VerifyReceiptFile(output, temp);
                    JsonSerializer.Serialize(output, edit);
                    output.Flush(true);
                }
                // Never replace an existing receipt. Incomplete staging files are not recovery inputs.
                File.Move(temp, path, overwrite: false);
            }
            using var locked = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var durable = ReadReceipt(locked, path);
            RequireClosed(card);
            if (!DeskApproval.InTime(Environment.TickCount64 - since)) throw new InvalidOperationException();
            var session = new CloseEditSession(edit, card.Key, binding, change.Restore);
            attempt.EnteringWrite?.Invoke();
            attempt.EnteredCommit = true;
            session.Commit(file, durable, default);
            return change;
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    private static string RecoveryDetails(Card card)
    {
        try
        {
            var preview = CheckChange(card, null, 0);
            if (preview.NewReceipt)
                return $"当前保存值：{ModeLabel(preview.Edit.Initial)}。\n未找到本项恢复记录，不能据此推断过去的设置。";
            string previous = ModeLabel(preview.Edit.Initial);
            return preview.Restore
                ? $"记录中的原值：{previous}\n当前保存值：{ModeLabel(preview.Edit.Target)}\n文件与变更后记录匹配。可点「关闭应用后修改或还原…」再次核对并确认还原。"
                : $"记录中的原值：{previous}\n当前文件与变更前记录一致，无需还原。";
        }
        catch (RunningInstance) { return "检测到相关程序，请先在原应用中正常退出，再核对。"; }
        catch (ReceiptMismatch) { return "恢复记录与当前文件不一致。可能已重建文件或更改其他选项。不会按旧记录覆盖，请在原应用中核对。"; }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return "无法核实文件和恢复记录。版本、访问权限、占用或记录格式可能已变化。请勿删除记录或强行重试。";
        }
    }

    private static void AddEditor(Control layout, Form dialog, Card card, Button check)
    {
        var review = new Button { Text = "核对恢复记录…", AutoSize = true };
        layout.Controls.Add(review);
        review.Click += (_, _) =>
        {
            if (!check.Enabled) return;
            string summary = RecoveryDetails(card);
            MessageBox.Show(dialog, $"{card.Name} · {card.Scope}\n\n{summary}\n\n原应用路径：{card.Route}\n本次只读，未修改设置。",
                "关闭设置 · 恢复记录", MessageBoxButtons.OK, MessageBoxIcon.Information);
        };
        var button = new Button { Text = "关闭应用后修改或还原…", AutoSize = true };
        layout.Controls.Add(button);
        button.Click += (_, _) =>
        {
            if (!check.Enabled || !button.Enabled) return;
            button.Enabled = check.Enabled = false;
            bool confirmed = false;
            var attempt = new EditAttempt();
            try
            {
                var change = CheckChange(card, null, 0);
                var current = change.Restore ? change.Edit.Target : change.Edit.Initial;
                var target = change.Restore ? change.Edit.Initial : change.Edit.Target;
                long since = Environment.TickCount64;
                if (MessageBox.Show(dialog,
                    $"{card.Name} · {card.Scope}\n当前保存值：「{ModeLabel(current)}」\n{(change.Restore ? "还原为" : "改为")}「{ModeLabel(target)}」？\n\n" +
                    "请保持应用关闭。见微将修改本地关闭选项，并保留不含配置原文的恢复记录。\n" +
                    (change.Restore ? "本次还原依据首次修改前的记录，不是本窗口的初值。" :
                        "若配置有其他变化，将停止按记录还原。可在原应用中选回「" + ModeLabel(change.Edit.Initial) + "」。"),
                    "确认关闭选项", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                confirmed = true;
                CheckChange(card, change, since, attempt);
                var after = CheckChange(card, null, 0);
                if (after.Edit != change.Edit || after.Restore == change.Restore || after.NewReceipt || Read(card) != target)
                    throw new IOException();
                MessageBox.Show(dialog, "已重新读取保存值：「" + ModeLabel(target) + "」。运行效果需重开应用核实。", "保存值已核对");
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                string message = attempt.EnteredCommit
                    ? "写入结果不确定。请先复查保存值和恢复记录，不要重复操作。"
                    : confirmed
                        ? "未写入应用设置。文件可能被占用、状态已改变或确认已超时。恢复记录可能已保存，请先核对。"
                        : "未修改。请关闭应用并核对版本。若配置或恢复记录发生变化，请使用原应用设置。";
                MessageBox.Show(dialog, message, "未完成");
            }
            finally
            {
                button.Enabled = check.Enabled = true;
                if (confirmed) check.PerformClick();
            }
        };
    }
}

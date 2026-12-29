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
            if (processes.Length != 0) throw new InvalidOperationException();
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

    private static Change CheckChange(Card card, Change? approved, long since)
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
            if (state == SettingReturn.Conflict) throw new InvalidOperationException();
            var change = new Change(edit, state == SettingReturn.Changed, stored == null);
            if (approved == null) return change;
            if (change != approved || !DeskApproval.InTime(Environment.TickCount64 - since)) throw new InvalidOperationException();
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
            new CloseEditSession(edit, card.Key, binding, change.Restore).Commit(file, durable, default);
            return change;
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    private static void AddEditor(Control layout, Form dialog, Card card, Button check)
    {
        var button = new Button { Text = "关闭应用后修改或还原…", AutoSize = true };
        layout.Controls.Add(button);
        button.Click += (_, _) =>
        {
            if (!check.Enabled || !button.Enabled) return;
            button.Enabled = check.Enabled = false;
            bool confirmed = false;
            try
            {
                var change = CheckChange(card, null, 0);
                var target = change.Restore ? change.Edit.Initial : change.Edit.Target;
                string Name(CloseMode mode) => mode == CloseMode.Confirm ? "弹窗确认" : "直接退出";
                long since = Environment.TickCount64;
                if (MessageBox.Show(dialog,
                    $"{card.Name} · {card.Scope}\n{(change.Restore ? "还原为" : "改为")}「{Name(target)}」？\n\n" +
                    "请保持应用关闭。见微将修改本地关闭选项，并保留不含配置原文的恢复记录。\n" +
                    "若配置有其他变化，将停止自动还原。可在原应用中选回「" + Name(change.Edit.Initial) + "」。",
                    "确认关闭选项", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                confirmed = true;
                CheckChange(card, change, since);
                var after = CheckChange(card, null, 0);
                if (after.Edit != change.Edit || after.Restore == change.Restore || after.NewReceipt || Read(card) != target)
                    throw new IOException();
                MessageBox.Show(dialog, "已重新读取保存值：「" + Name(target) + "」。运行效果需重开应用核实。", "保存值已核对");
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                MessageBox.Show(dialog, confirmed ? "未确认结果。请先复查，不要重复操作。若需还原，请在原应用核对。" :
                    "未修改。请关闭应用并核对版本。若配置或恢复记录发生变化，请使用原应用设置。", "未完成");
            }
            finally
            {
                button.Enabled = check.Enabled = true;
                if (confirmed) check.PerformClick();
            }
        };
    }
}

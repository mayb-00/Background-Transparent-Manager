using BTM.Core;
using Microsoft.Win32;
using System.Security.Cryptography;
using System.Text;

namespace BTM.App;

// Not driven by user cards. Only a machine-bound build, in its authorized account,
// can preview existing direct, quoted, argument-free HKCU Run values. No services, tasks or HKLM writes.
internal sealed class LoginBatch(LabProfile profile) : ILoginStore
{
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Approval = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string Ledger = @"Software\BTM\LoginReceipts";
    private static string Id(string name) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(name.ToUpperInvariant())));
    private void Authorize()
    {
        ManagedSession.RequireDesktop(profile);
        if (profile.Host == null || !profile.Host.Authorized(new WindowsInventory(profile.Rule).Scan())) throw new InvalidOperationException("本机身份或授权版本无法核对。");
    }
    private LoginItem Describe(string name, string path)
    {
        if (name.Equals(profile.Rule.Run.Value, StringComparison.OrdinalIgnoreCase) ||
            !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || path.Length > 253 || path.Contains('%') || path.Contains('"') ||
            StudyInventory.Roots.Any(root => path.StartsWith(Path.Combine(root, profile.Rule.DefaultFolder) + "\\", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException();
        StudyInventory.CheckPath(path);
        using var input = File.OpenRead(path);
        var publisher = WindowsApi.VerifiedSigner(path) ?? throw new InvalidDataException();
        var item = new LoginItem(name, path, publisher, Convert.ToHexString(SHA256.HashData(input)));
        if (!item.Valid) throw new InvalidDataException();
        return item;
    }
    public void Check(LoginItem item)
    {
        using var approval = Registry.CurrentUser.OpenSubKey(Approval);
        if (approval?.GetValueNames().Contains(item.Name, StringComparer.OrdinalIgnoreCase) == true || Describe(item.Name, item.File) != item)
            throw new InvalidOperationException("登录偏好或文件身份已变化。");
    }
    public LoginItem? Saved(string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(Ledger);
        return Read(key, Id(name));
    }
    private static LoginItem? Read(RegistryKey? key, string id)
    {
        if (key?.GetValue(id) is not { } raw) return null;
        if (raw is not byte[] bytes) throw new InvalidDataException();
        var item = LoginReceipt.Decode(bytes);
        if (Id(item.Name) != id) throw new InvalidDataException();
        return item;
    }
    public void Save(LoginItem item)
    {
        using var key = Registry.CurrentUser.CreateSubKey(Ledger);
        if (Saved(item.Name) != null) throw new InvalidDataException();
        key.SetValue(Id(item.Name), LoginReceipt.Encode(item), RegistryValueKind.Binary);
        key.Flush();
    }
    public void Release(LoginItem item)
    {
        Authorize();
        using var key = Registry.CurrentUser.OpenSubKey(Ledger, true) ?? throw new InvalidDataException();
        using var pinned = File.OpenRead(item.File);
        Check(item);
        if (Saved(item.Name) != item || Current(item.Name) != item.Command) throw new InvalidDataException();
        key.DeleteValue(Id(item.Name));
        key.Flush();
    }
    public string? Current(string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(Run) ?? throw new InvalidDataException();
        if (!key.GetValueNames().Contains(name, StringComparer.OrdinalIgnoreCase)) return null;
        return key.GetValueKind(name) == RegistryValueKind.String && key.GetValue(name) is string line ? line : throw new InvalidDataException();
    }
    public void Replace(LoginItem item, bool restore)
    {
        Authorize();
        using var key = Registry.CurrentUser.OpenSubKey(Run, true) ?? throw new InvalidDataException();
        using var pinned = File.OpenRead(item.File);
        Check(item);
        if (Saved(item.Name) != item || Current(item.Name) != (restore ? null : item.Command)) throw new InvalidDataException();
        if (restore) key.SetValue(item.Name, item.Command, RegistryValueKind.String);
        else key.DeleteValue(item.Name, true);
        key.Flush();
    }
    private List<LoginItem> Candidates(bool restore)
    {
        var result = new List<LoginItem>();
        using var key = Registry.CurrentUser.OpenSubKey(restore ? Ledger : Run);
        if (key == null) return result;
        foreach (var name in key.GetValueNames())
        {
            if (restore) { if (Read(key, name) is { } item) result.Add(item); continue; }
            try
            {
                if (Current(name) is not { Length: > 4 } line || line[0] != '"' || line[^1] != '"' || Saved(name) != null) continue;
                var item = Describe(name, line[1..^1]);
                Check(item);
                result.Add(item);
            }
            catch (Exception e) when (e is not OutOfMemoryException) { /* not eligible */ }
        }
        return result;
    }
    internal static void Show(Form owner, LabProfile profile)
    {
        var store = new LoginBatch(profile);
        store.Authorize();
        var mode = MessageBox.Show(owner, "是：查看已限制的登录项并选择恢复。\n否：查看可限制的登录项。\n取消：返回。\n\n仅当前账户、Program Files 下签名程序的无参数直接登录项。不会处理已登记主应用。", "选择操作", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button3);
        if (mode is not (DialogResult.Yes or DialogResult.No)) return;
        bool restore = mode == DialogResult.Yes;
        var items = store.Candidates(restore);
        if (items.Count == 0) { MessageBox.Show(owner, "未找到符合条件的项目。其他启动方式不在此范围。"); return; }
        using var dialog = new Form { Text = restore ? "选择恢复登录项" : "选择限制登录项", StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(780, 420), Font = owner.Font };
        var list = new CheckedListBox { Dock = DockStyle.Fill, HorizontalScrollbar = true, CheckOnClick = true };
        foreach (var item in items) list.Items.Add($"{item.Name}  ·  {item.Publisher}  ·  {item.File}", false);
        var next = new Button { Text = "核对选择…", Dock = DockStyle.Bottom, Height = 45, DialogResult = DialogResult.OK };
        dialog.Controls.Add(list); dialog.Controls.Add(next);
        if (dialog.ShowDialog(owner) != DialogResult.OK || list.CheckedIndices.Count == 0) return;
        var chosen = list.CheckedIndices.Cast<int>().Select(i => items[i]).ToArray();
        if (chosen.Length > 8) throw new InvalidOperationException("每次最多选择 8 项。");
        var plan = BatchLogin.Preview(store, chosen, restore);
        string summary = string.Join("\n", chosen.Select(i => i.Name + " → " + i.Command));
        if (restore) summary += $"\n\n需写回 {plan.Writes} 项；原值已在、仅解除回执 {plan.ReleaseOnly} 项。";
        if (MessageBox.Show(owner, summary + "\n\n" + (restore ? "恢复后软件可能在登录时启动。" : "将备份并移除以上登录项，可能影响通知、同步等功能。请勿选择系统、安全或工作所需软件。") +
            "不会结束当前程序。逐项处理，中断时部分可能已完成；可从此菜单核对和恢复。确认？", dialog.Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        using var slot = new LaunchSlot(profile.LaunchScope);
        if (slot.Enter(false) != LaunchAdmission.Acquired) throw new InvalidOperationException("请先等待原受管会话结束。");
        using var gate = new Mutex(false, @"Local\BTM.Batch." + profile.Sid);
        try { if (!gate.WaitOne(0)) throw new InvalidOperationException("另一批操作仍在进行。"); }
        catch (AbandonedMutexException) { }
        try { store.Authorize(); plan.Commit(); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { throw new InvalidOperationException("批量操作未完成。请检查原文件、用户启动偏好和已保存的恢复记录，不要覆盖外部变更。", ex); }
        finally { gate.ReleaseMutex(); }
        MessageBox.Show(owner, $"已逐项回读确认 {chosen.Length} 项。", dialog.Text);
    }
}

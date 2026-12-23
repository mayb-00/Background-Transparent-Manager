using BTM.Core;
using System.Text.Json;

namespace BTM.App;

internal static class RulePicker
{
    private static FileStream Local(string path, string extension)
    {
        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full);
        if (root is not { Length: 3 } || !char.IsAsciiLetter(root[0]) || full.AsSpan(2).Contains(':') ||
            !full.EndsWith(extension, StringComparison.OrdinalIgnoreCase) || new DriveInfo(root).DriveType != DriveType.Fixed)
            throw new InvalidDataException("请选择本机固定磁盘上的 JSON 规则文件。");
        var file = new FileInfo(full);
        var parts = full[root.Length..].Split(Path.DirectorySeparatorChar);
        var current = root;
        foreach (string part in parts)
        {
            current = Path.Combine(current, part);
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("不读取链接或重定向目录。");
        }
        return file.OpenRead();
    }

    internal static Rule Read(string path)
    {
        using var stream = Local(path, ".json");
        return RuleReview.Read(stream);
    }

    internal static StudyRule ReadCard(string path)
    {
        using var stream = Local(path, ".btmcard");
        var bytes = new byte[65537];
        int n = stream.ReadAtLeast(bytes, bytes.Length, false);
        return StudyRule.Decode(bytes.AsSpan(0, n));
    }

    internal static Rule? Choose(Form owner)
    {
        if (LabProfile.Current != null) return null;
        using var picker = new OpenFileDialog { Title = "打开本机只读规则", Filter = "JSON 规则 (*.json)|*.json",
            CheckFileExists = true, DereferenceLinks = false, RestoreDirectory = true, AddToRecent = false };
        if (picker.ShowDialog(owner) != DialogResult.OK) return null;
        try
        {
            var rule = Read(picker.FileName);
            var info = RuleReview.Describe(rule);
            string text = $"{rule.DisplayName}\n\n规则声明：{info.Programs} 个程序、{info.Services} 个服务、登录项和计划任务。\n" +
                $"标注已测版本：{info.TestedVersions} 个。以上是规则内容，不是本机检查结果。\n\n" +
                "仅在信任规则来源时继续。将读取对应的本机安装、启动配置和运行状态，不启动应用、不修改设置。关闭窗口即忘记本次选择。";
            return MessageBox.Show(owner, text, "打开只读检查？", MessageBoxButtons.OKCancel,
                MessageBoxIcon.Information, MessageBoxDefaultButton.Button2) == DialogResult.OK ? rule : null;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            MessageBox.Show(owner, "无法读取只读规则。请选择固定磁盘上非链接、64 KiB 以内的 UTF-8 JSON，检查字段、路径和组件引用。",
                "没有切换应用", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return null;
        }
    }

    internal static int Review(string[] args)
    {
        using var output = new StreamWriter(Console.OpenStandardOutput(), new System.Text.UTF8Encoding(false));
        try
        {
            if (args is ["--check-card", var input])
            {
                var card = ReadCard(input);
                output.WriteLine(JsonSerializer.Serialize(new { valid = true, programs = card.Components.Length, services = card.Services.Length }));
            }
            else if (args is ["--compare-cards", var before, var after])
            {
                var a = ReadCard(before);
                var b = ReadCard(after);
                output.WriteLine(JsonSerializer.Serialize(new { valid = true, changes = a.Diff(b), overlap = a.Shares(b), delta = CardDelta.Compare(a, b) }));
            }
            else if (args is ["--check-rule", var file])
                output.WriteLine(JsonSerializer.Serialize(new { valid = true, inventory = RuleReview.Describe(Read(file)) }));
            else if (args is ["--compare-rules", var oldFile, var newFile])
            {
                var previous = Read(oldFile);
                var next = Read(newFile);
                output.WriteLine(JsonSerializer.Serialize(new { valid = true, inventory = RuleReview.Describe(next), changes = RuleReview.Changes(previous, next) }));
            }
            else { output.WriteLine("{\"valid\":false,\"error\":\"usage\"}"); return 2; }
            return 0;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            string reason = e switch
            {
                JsonException => "json-or-schema",
                System.Text.DecoderFallbackException => "encoding",
                InvalidDataException => "invalid-rule-or-location",
                _ => "unreadable"
            };
            output.WriteLine(JsonSerializer.Serialize(new { valid = false, error = reason }));
            return 1;
        }
    }
}

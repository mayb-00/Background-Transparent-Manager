namespace BTM.Core;

// Two observations of paths, not an attribution, activity detector or kill list.
public sealed record FolderMember(string File, int Id, long Created);
public sealed class FolderObservation
{
    private readonly FolderMember[] members;
    private readonly string anchor;
    private readonly string selected;
    private readonly int unknown;
    public bool ActionAuthorized => false;

    public FolderObservation(string anchor, string selected, IEnumerable<FolderMember> entries, int unknown)
    {
        static bool Leaf(string s) => s is { Length: > 4 and <= 255 } && s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            && s.IndexOfAny(['/', '\\', ':']) < 0 && !s.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c) is
                System.Globalization.UnicodeCategory.Format or System.Globalization.UnicodeCategory.LineSeparator or
                System.Globalization.UnicodeCategory.ParagraphSeparator);
        members = entries.Take(513).ToArray();
        if (string.IsNullOrWhiteSpace(anchor) || !Leaf(selected) || unknown < 0 || members.Length > 512 ||
            members.Any(m => m == null || !Leaf(m.File) || m.Id <= 0 || m.Created <= 0) ||
            members.DistinctBy(m => m.Id).Count() != members.Length) throw new InvalidDataException();
        this.anchor = anchor;
        this.selected = selected;
        this.unknown = unknown;
    }

    public string Describe(FolderObservation? first)
    {
        if (first != null && (first.anchor != anchor || first.selected != selected))
            throw new InvalidOperationException("所选程序或目录清单已变，请重新选择。");
        var names = members.Concat(first?.members ?? []).Select(m => m.File).Append(selected);
        if (names.GroupBy(n => n, StringComparer.OrdinalIgnoreCase).Any(group => group.Distinct().Count() != 1))
            throw new InvalidOperationException("文件名大小写不一致，无法比较。");
        bool Main(FolderMember m) => m.File == selected;
        var lines = new List<string> { $"{selected}   /   本次核对",
            $"所选程序 {members.Count(Main)} 个实例 · 同目录其他程序 {members.Count(m => !Main(m))} 个实例" };
        if (unknown != 0) lines.Add($"另有 {unknown} 项同名进程未能核实路径或身份。");
        if (members.Length == 0) lines.Add("此刻在核对范围内未见已匹配实例，不代表后台完全干净。");
        foreach (var group in members.GroupBy(m => m.File).OrderBy(g => g.Key))
        {
            var retained = first == null ? 0 : group.Count(first.members.Contains);
            lines.Add(first == null ? $"{group.Key} × {group.Count()}" :
                $"{group.Key} · 两次均见 {retained}，仅本次见 {group.Count() - retained}");
        }
        if (first != null)
        {
            lines.Add($"首次见、本次未匹配 {first.members.Except(members).Count()} 个；未匹配不一定已退出。");
            if (first.unknown != 0) lines.Add($"首次还有 {first.unknown} 项身份未核实，比较范围不完整。");
        }
        lines.Add("只看所选文件所在目录内的 .exe，不查子目录、其他目录或服务登记。同目录不等于归属，不能凭此结束进程。");
        return string.Join("\r\n", lines);
    }
}

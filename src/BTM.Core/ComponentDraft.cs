namespace BTM.Core;

// A draft contains no launch or management fields. Unselected suggestions never enter a card.
public sealed record ComponentOption(string File, bool Shared, PurposeHint[] Hints);
public sealed class ComponentDraft
{
    private readonly byte[] source;
    private readonly ComponentOption[] options;
    public IReadOnlyList<ComponentOption> Options => Array.AsReadOnly(options);
    public bool Partial { get; }
    public ComponentDraft(StudyRule card, IEnumerable<StudyRule> library, IEnumerable<string> signedRelativeFiles, bool partial,
        IReadOnlyDictionary<string, PurposeHint[]>? hints = null)
    {
        source = card.Encode();
        var other = library.Where(c => c.Key != card.Key).SelectMany(c => c.Components.Select(p => c.Folder + "\\" + p.File))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var seen = card.Components.Select(p => p.File).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var result = new List<ComponentOption>();
        int inspected = 0;
        foreach (var file in signedRelativeFiles)
        {
            if (++inspected > 64 || result.Count == 32) { partial = true; break; }
            if (!seen.Add(file)) continue;
            try { (card with { Components = [new(file, Role.Main, "候选")] }).Validate(); }
            catch (InvalidDataException) { partial = true; continue; }
            result.Add(new(file, other.Contains(card.Folder + "\\" + file), hints?.GetValueOrDefault(file) ?? []));
        }
        options = [.. result.OrderBy(x => x.File, StringComparer.OrdinalIgnoreCase)];
        Partial = partial;
    }
    public StudyRule Preview(StudyRule current, params int[] selected)
    {
        if (!source.SequenceEqual(current.Encode()) || selected.Length == 0 || current.Components.Length + selected.Length > 32 ||
            selected.Distinct().Count() != selected.Length || selected.Any(i => i < 0 || i >= options.Length || options[i].Shared))
            throw new InvalidOperationException("知识卡已变化、选择无效、存在重叠声明或超过 32 个程序上限。");
        var list = current.Components.ToList();
        foreach (int index in selected.Order())
        {
            int n = list.Count;
            string label;
            do { label = $"待核对组件 {++n}"; } while (list.Any(c => c.Label == label));
            list.Add(new(options[index].File, Role.Background, label));
        }
        var next = current with { Components = [.. list] };
        next.Validate();
        return next;
    }
}

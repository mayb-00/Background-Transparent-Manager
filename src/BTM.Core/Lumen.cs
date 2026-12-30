namespace BTM.Core;

// No file names, process handles, user prompts or executable verbs cross the model boundary.
public enum LumenTopic { Settings, Startup, Background }
public enum LumenSource { Layout, Observation, Documentation, Dictionary }
public sealed record LumenFact(string Name, string Version, LumenTopic Topic, LumenSource Source, string Finding, string Limit)
{
    public string? SourceReference { get; init; }
    public StudyPin? Pin { get; init; }
}
public sealed record LumenQuery(string Name, string? Version, LumenTopic Topic);
public sealed record LumenOption(int Index, LumenSource Source, string Finding);
public sealed record LumenPrompt(Guid Request, LumenTopic Topic, IReadOnlyList<LumenOption> Options);
public sealed record LumenSelection(Guid Request, int Index);
public interface ILumenRanker
{
    Task<LumenSelection?> SelectAsync(LumenPrompt prompt, CancellationToken cancellation);
}

public sealed record LumenAnswer(IReadOnlyList<LumenFact> Evidence, string NextStep)
{
    public bool ActionAuthorized => false;
}

public sealed class LumenLibrary
{
    private readonly LumenFact[] facts;
    private static bool Text(string? value, int size) => value != null && value.Length <= size &&
        !string.IsNullOrWhiteSpace(value) && value == value.Trim() && !value.Any(c => char.IsControl(c) ||
            char.GetUnicodeCategory(c) is System.Globalization.UnicodeCategory.Format or
            System.Globalization.UnicodeCategory.LineSeparator or System.Globalization.UnicodeCategory.ParagraphSeparator);

    public LumenLibrary(IEnumerable<LumenFact> items)
    {
        facts = items.Take(257).ToArray();
        if (facts.Length > 256 || facts.Any(f => f == null || !Text(f.Name, 80) || !Text(f.Version, 64) ||
            !Enum.IsDefined(f.Topic) || !Enum.IsDefined(f.Source) || !Text(f.Finding, 280) || !Text(f.Limit, 180) ||
            (f.SourceReference is not null && !Text(f.SourceReference, 200)) ||
            (f.Pin is { } pin && (f.Topic != LumenTopic.Settings || f.Source != LumenSource.Layout ||
                f.SourceReference is null || pin.Compare(f.Version, f.Version, pin.Image, pin.ResourceHash) != StudyMatch.Same))))
            throw new InvalidDataException();
        // Never report a match for a version group containing unverified siblings.
        if (facts.Any(f => f.Pin is not null && facts.Any(g => g.Topic == f.Topic && g.Version == f.Version &&
                g.Name.Equals(f.Name, StringComparison.OrdinalIgnoreCase) && g.Pin != f.Pin)))
            throw new InvalidDataException();
    }

    public string[] Names => facts.Select(f => f.Name).Distinct(StringComparer.OrdinalIgnoreCase).Order().ToArray();

    public LumenFact[] SearchSettings(string keyword, LumenTopic? topic = null)
    {
        if (keyword is null || keyword.Length > 80 || keyword.Any(char.IsControl) ||
            topic is not (null or LumenTopic.Settings or LumenTopic.Startup))
            return [];

        bool showAll = string.IsNullOrWhiteSpace(keyword);
        return facts.Where(f => f.Topic is LumenTopic.Settings or LumenTopic.Startup)
            .Where(f => topic is null || f.Topic == topic)
            .Where(f => showAll || f.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                f.Finding.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            .Distinct()
            .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(f => f.Version, StringComparer.Ordinal)
            .ThenBy(f => f.Topic)
            .ToArray();
    }

    public LumenAnswer FollowSetting(LumenFact selected)
    {
        if (selected is null || selected.Topic is not (LumenTopic.Settings or LumenTopic.Startup) ||
            !facts.Contains(selected))
            throw new ArgumentException("请选择库内的设置或启动条目。", nameof(selected));

        var answer = Find(new(selected.Name, selected.Version, selected.Topic));
        var evidence = answer.Evidence.Where(f => f != selected).Prepend(selected).ToArray();
        return new(Array.AsReadOnly(evidence), answer.NextStep);
    }

    public LumenAnswer Find(LumenQuery query)
    {
        string next = query.Topic switch
        {
            LumenTopic.Settings => "先看应用菜单和托盘菜单里的设置，按选项原文区分相邻开关。更改前记下原值，保存后重开设置核对。",
            LumenTopic.Startup => "分别核对软件里的开机启动和 Windows「设置 → 应用 → 启动」。登记不等于实际启动。",
            LumenTopic.Background => "使用应用自己的退出入口。退出后核对还在运行的组件，分清先存、共享和本次新增；无法归属的单列。",
            _ => throw new ArgumentOutOfRangeException(nameof(query))
        };
        var hits = facts.Where(f => f.Name.Equals(query.Name, StringComparison.OrdinalIgnoreCase) &&
            (query.Version == null || query.Version == f.Version) && query.Topic == f.Topic).ToArray();
        return new(Array.AsReadOnly(hits), next);
    }

    // Opt-in integration point for a future local ranker. The shipped app never supplies one.
    public async Task<LumenFact?> SelectAsync(LumenQuery query, ILumenRanker ranker, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var evidence = Find(query).Evidence;
        if (evidence.Count == 0) return null;
        var options = evidence.Select((f, i) => new LumenOption(i, f.Source, f.Finding)).ToArray();
        var prompt = new LumenPrompt(Guid.NewGuid(), query.Topic, Array.AsReadOnly(options));
        var answer = await ranker.SelectAsync(prompt, token).WaitAsync(token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return answer != null && answer.Request == prompt.Request && (uint)answer.Index < (uint)evidence.Count
            ? evidence[answer.Index] : null;
    }
}

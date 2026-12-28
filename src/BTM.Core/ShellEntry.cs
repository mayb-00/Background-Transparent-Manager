namespace BTM.Core;

public enum EntryReading { Unconfirmed, NotObserved, Registered }

// These are historical registry matches, never evidence of shell visibility or safe invocation.
public sealed record ShellEntry(bool MountSeen, bool LabelMatches, bool ClassOverride,
    bool MachineMatches, bool MergedMatches)
{
    public static EntryReading Compare(ShellEntry? first, ShellEntry? second)
    {
        if (first is null || first != second || first.ClassOverride) return EntryReading.Unconfirmed;
        if (!first.MountSeen)
            return first.LabelMatches || first.MachineMatches || first.MergedMatches
                ? EntryReading.Unconfirmed : EntryReading.NotObserved;
        return first.LabelMatches && first.MachineMatches && first.MergedMatches
            ? EntryReading.Registered : EntryReading.Unconfirmed;
    }
}

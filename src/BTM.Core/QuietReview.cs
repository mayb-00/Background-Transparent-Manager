namespace BTM.Core;

public static class QuietReview
{
    public static string Compare(DeskPin[] before, DeskPin[] after)
    {
        static bool Valid(DeskPin[] group) => group.Length <= 60 && group.DistinctBy(p => p.Id).Count() == group.Length &&
            group.All(p => p.Id > 0 && p.Created > 0 && !string.IsNullOrWhiteSpace(p.File));
        if (before.Length == 0 || !Valid(before) || !Valid(after)) return "incomplete";
        if (after.Length == 0) return "empty-sample";
        if (after.Any(p => !before.Contains(p))) return "retain-changed";
        return after.Length == before.Length ? "same-sample" : "subset-sample";
    }
}

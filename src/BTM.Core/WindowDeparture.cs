namespace BTM.Core;

// Two observations of an unchanged group without the original visible window.
// Neither the reason for hiding nor the presence of a tray icon is implied.
public static class WindowDeparture
{
    public static bool Matches(DeskPin[] original, DeskPin[] current)
    {
        if (original.Count(p => p.Window != 0) != 1 || original.Any(p => (p.Window != 0) != (p.WindowThread != 0)))
            return false;
        var hidden = original.Select(p => p with { Window = 0, WindowThread = 0 }).ToArray();
        return QuietReview.Compare(hidden, current) == "same-sample";
    }

    public static string Review(DeskPin[] original, DeskPin[] first, DeskPin[] second, long gapMs, bool interrupted) =>
        !interrupted && gapMs is >= 5000 and <= 15000 && Matches(original, first) && Matches(original, second)
            ? "window-gone-group-present" : "retain-changed";
}

namespace BTM.Core;

// Plans one evidence request, never a click. A new window requires a new observation.
public sealed record ResearchRoute(string Stage, SurfaceAdvice Advice)
{
    public bool ActionAuthorized => false;

    public static ResearchRoute Login(string product, IReadOnlyList<PublicControl> nodes, bool complete, bool popup)
    {
        SurfaceAdvice Ask(SurfaceIntent intent) => SurfaceStudy.Suggest(intent, product, nodes, complete, popup);
        var preference = Ask(SurfaceIntent.LoginPreference);
        if (preference.Status != "gap") return new("preference", preference);
        if (popup) return new("settings", Ask(SurfaceIntent.Settings));
        var general = Ask(SurfaceIntent.General);
        if (general.Status == "gap") return new("settings", Ask(SurfaceIntent.Settings));
        var tabs = nodes.Where(n => SurfaceStudy.Recognize(n.Label, product) == SurfaceIntent.General).ToArray();
        // A selected navigation tab and a matching heading corroborate the current page.
        // Do not treat an unselected duplicate as a second path to click.
        if (tabs.Length is 1 or 2 && tabs.All(n => n.Enabled && n.Label == tabs[0].Label) &&
            tabs.Count(n => n.Role == SurfaceRole.Tab && n.Selected == true) == 1 &&
            tabs.Count(n => n.Role == SurfaceRole.Label) == tabs.Length - 1)
            return new("visual-review", preference);
        return new("general", general);
    }
}

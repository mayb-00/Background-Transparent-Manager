namespace BTM.Core;

// A checklist, never an authorization or a statement that uninstall is safe.
public enum HandoffStep
{
    WaitForSession, VerifyOriginalBuild, InspectRecovery, KeepManagedDeployment, CheckLinks,
    ResolveLoginReceipts, CheckLibrary, ReviewCardVersions, ReviewSharedUse, VerifyOtherAccounts
}
public static class HandoffReview
{
    public static HandoffStep[] Plan(string journal, string recovery, string session, string desktop, string menu,
        int? links, int? logins, int? cards, int? shared, int? upgrades, int? unknown)
    {
        var steps = new List<HandoffStep>();
        if (session is "Observing" or "Pending" or "Cleaning") steps.Add(HandoffStep.WaitForSession);
        if (session is not ("None" or "Observing" or "Pending" or "Cleaning") ||
            desktop is not ("Missing" or "Owned" or "StaleTarget" or "Conflict") ||
            menu is not ("Missing" or "Owned" or "StaleTarget" or "Conflict")) steps.Add(HandoffStep.VerifyOriginalBuild);
        if ((journal, recovery) == ("Managed", "ManagedValues")) steps.Add(HandoffStep.KeepManagedDeployment);
        else if ((journal, recovery) is not (("None", "NotRequired") or ("Restored", "Released"))) steps.Add(HandoffStep.InspectRecovery);
        if (desktop != "Missing" || menu != "Missing" || links != 0) steps.Add(HandoffStep.CheckLinks);
        if (logins != 0) steps.Add(HandoffStep.ResolveLoginReceipts);
        if (cards is null or < 0 or > 128 || shared is null or < 0 || upgrades is null or < 0 || unknown is null or < 0 ||
            (long?)upgrades + unknown > cards || shared > cards * (cards - 1) / 2) steps.Add(HandoffStep.CheckLibrary);
        if (upgrades != 0 || unknown != 0) steps.Add(HandoffStep.ReviewCardVersions);
        if (shared != 0) steps.Add(HandoffStep.ReviewSharedUse);
        steps.Add(HandoffStep.VerifyOtherAccounts);
        return [.. steps];
    }
}

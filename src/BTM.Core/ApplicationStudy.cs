namespace BTM.Core;

// A derived, version-specific dossier. These types deliberately have no action or command fields.
public enum EvidenceBasis { Declaration, Snapshot, Series, SavedSummary, UserChoice, Unresolved }
public enum StudyFinding
{
    Tray, Background, Service, SharedFile, SharedService, MultipleMain, HiddenMain, EnabledLogin,
    ParentPair, NoParent, ShellHint, ManagerHint, Clear, Persists, Returns, LoginChange, Gap,
    VersionMismatch, NoSnapshot, UnverifiedVersion, LoginUnknown, AmbiguousLabel, NotObserved
}
public sealed record StudyEvidence(EvidenceBasis Basis, StudyFinding Finding, int Count);
public sealed record ComponentLink(string Label, Role Role, string Parent, bool ParentInSnapshot, int Instances);
public enum StudyAdvice { ValidateIdentity, ReviewSharing, CheckActivation, PreserveWork, ContinueSampling, PreferObservation }
public sealed record ApplicationStudy(int Schema, StudyEvidence[] Evidence, ComponentLink[] Links, StudyAdvice Advice)
{
    public static ApplicationStudy Describe(StudyRule card, IEnumerable<StudyRule> library, StudyPoint? point,
        BehaviorFacts? saved = null, BehaviorFacts? series = null)
    {
        card.Validate();
        var evidence = new List<StudyEvidence>();
        void Add(EvidenceBasis basis, StudyFinding finding, int n = 1)
        {
            if (n > 0) evidence.Add(new(basis, finding, n));
        }
        void Counts(BehaviorFacts? facts, EvidenceBasis source)
        {
            if (facts == null) return;
            if (!facts.Valid) throw new InvalidDataException();
            Add(source, StudyFinding.Clear, facts.Empty);
            Add(source, StudyFinding.Persists, facts.Background);
            Add(source, StudyFinding.Returns, facts.Returns);
            Add(source, StudyFinding.LoginChange, facts.LoginChanges);
            Add(source, StudyFinding.Gap, facts.Gaps);
        }
        const EvidenceBasis declared = EvidenceBasis.Declaration, observed = EvidenceBasis.Snapshot, unknown = EvidenceBasis.Unresolved;
        Add(declared, StudyFinding.Tray, card.Components.Count(p => p.Role == Role.Tray));
        Add(declared, StudyFinding.Background, card.Components.Count(p => p.Role == Role.Background));
        Add(declared, StudyFinding.Service, card.Services.Length);
        Add(unknown, StudyFinding.AmbiguousLabel, card.Components.GroupBy(p => (p.Role, p.Label)).Count(g => g.Count() > 1));
        var others = library.Where(c => c.Key != card.Key).ToArray();
        static IEnumerable<string> Paths(StudyRule c) => c.Components.Select(x => c.Folder + "\\" + x.File);
        Add(declared, StudyFinding.SharedFile, Paths(card).Intersect(others.SelectMany(Paths), StringComparer.OrdinalIgnoreCase).Count());
        Add(declared, StudyFinding.SharedService, card.Services.Intersect(others.SelectMany(c => c.Services), StringComparer.OrdinalIgnoreCase).Count());
        Counts(saved, EvidenceBasis.SavedSummary);
        ComponentLink[] links = [];
        if (point is not { Complete: true }) Add(unknown, StudyFinding.NoSnapshot);
        else if (string.IsNullOrWhiteSpace(point.Version) || point.Version == "未知") Add(unknown, StudyFinding.UnverifiedVersion);
        else if (point.Version != card.Version) Add(unknown, StudyFinding.VersionMismatch);
        else
        {
            Counts(series, EvidenceBasis.Series);
            var live = point.Processes;
            int main = live.Count(p => p.Role == Role.Main);
            if (main > 1) Add(observed, StudyFinding.MultipleMain, main);
            if (point.State == RuntimeState.MainHidden) Add(observed, StudyFinding.HiddenMain);
            Add(observed, StudyFinding.Tray, live.Count(p => p.Role == Role.Tray));
            Add(observed, StudyFinding.Background, live.Count(p => p.Role == Role.Background));
            if (point.Enabled is int n) Add(observed, StudyFinding.EnabledLogin, n);
            else Add(unknown, StudyFinding.LoginUnknown);
            if (live.Length == 0) Add(observed, StudyFinding.NotObserved);
            Add(observed, StudyFinding.ShellHint, live.Count(p => p.Role == Role.Main && p.Source == ParentHint.Shell));
            Add(observed, StudyFinding.ManagerHint, live.Count(p => p.Role == Role.Main && p.Source == ParentHint.Manager));
            var byId = live.GroupBy(p => p.Id).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.Single());
            links = live.GroupBy(child =>
            {
                bool match = child.Parent > 0 && byId.TryGetValue(child.Parent, out var parent) && parent.Created < child.Created;
                return (child.Label, child.Role, Parent: match ? byId[child.Parent].Label : "", Match: match);
            }).Select(g => new ComponentLink(g.Key.Label, g.Key.Role, g.Key.Parent, g.Key.Match, g.Count())).ToArray();
            Add(observed, StudyFinding.ParentPair, links.Where(l => l.ParentInSnapshot).Sum(l => l.Instances));
            Add(unknown, StudyFinding.NoParent, links.Where(l => !l.ParentInSnapshot).Sum(l => l.Instances));
        }
        bool Has(params StudyFinding[] kinds) => evidence.Any(f => kinds.Contains(f.Finding));
        var advice = Has(StudyFinding.VersionMismatch, StudyFinding.UnverifiedVersion, StudyFinding.NoSnapshot, StudyFinding.AmbiguousLabel) ? StudyAdvice.ValidateIdentity :
            Has(StudyFinding.SharedFile, StudyFinding.SharedService) ? StudyAdvice.ReviewSharing :
            Has(StudyFinding.LoginChange, StudyFinding.Returns, StudyFinding.EnabledLogin) ? StudyAdvice.CheckActivation :
            Has(StudyFinding.Persists, StudyFinding.HiddenMain) || evidence.Any(f => f.Basis == observed && f.Finding is StudyFinding.Tray or StudyFinding.Background) ? StudyAdvice.PreserveWork :
            Has(StudyFinding.Gap, StudyFinding.LoginUnknown) || evidence.Where(f => f.Finding == StudyFinding.Clear).Sum(f => f.Count) < 2 ? StudyAdvice.ContinueSampling : StudyAdvice.PreferObservation;
        return new(1, [.. evidence], links, advice);
    }
}

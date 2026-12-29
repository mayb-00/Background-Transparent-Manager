namespace BTM.Core;

public enum CohortState { Watching, Settling, AlreadyEmpty, ReviewSingle, Retained, Revoked, Spent }

// One observed generation. Inputs are trusted adapter observations, not model text or an IPC contract.
// ReviewSingle is a one-shot handoff for final validation, never an execution ticket.
public sealed class ExitCohort
{
    private readonly Lock gate = new();
    private readonly DeskPin main, child;
    private readonly DepartureWitness witness;
    private readonly long start;
    private long last, exitAt = -1;
    private CohortState state = CohortState.Watching;
    public bool ActionAuthorized => false;

    public ExitCohort(OfflineProfile profile, DeskPin[] baseline, DeskPin[] first, DeskPin[] second,
        int observedParent, long startedMs)
    {
        if (startedMs < 0 || baseline.Length != 0 || first.Length is < 2 or > 60 || second.Length != first.Length ||
            first.DistinctBy(x => x.Id).Count() != first.Length || !first.ToHashSet().SetEquals(second) ||
            second.Count(x => x.Window != 0) != 1 || second.Count(x => x.File == profile.Residual) != 1)
            throw new InvalidDataException();
        witness = new DepartureWitness(profile, second, observedParent);
        main = second.Single(p => p.Window != 0);
        child = second.Single(p => p.File == profile.Residual);
        if (child.Created <= main.Created || child.Parent != main.Id || main.Id == child.Id ||
            child.File.Equals(main.File, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException();
        start = last = startedMs;
    }

    private bool Fresh(long now) => now >= last && now - start < 90000;

    // Host must signal any observed re-entry or lost coverage, even between identical snapshots.
    public CohortState Invalidate()
    {
        lock (gate)
        {
            if (state is CohortState.Watching or CohortState.Settling or CohortState.ReviewSingle)
                state = CohortState.Retained;
            return state;
        }
    }

    public CohortState Revoke()
    {
        lock (gate)
            return state is CohortState.Spent or CohortState.Retained or CohortState.AlreadyEmpty
                ? state : state = CohortState.Revoked;
    }

    public CohortState ObserveExit(long now, long signalMs, DeskPin? explicitExit, int? heldExitCode,
        DeskPin[]? remaining, bool protectedOrUnknown)
    {
        lock (gate)
        {
            if (state is not (CohortState.Watching or CohortState.Settling))
                return state == CohortState.ReviewSingle ? state = CohortState.Retained : state;
            if (!Fresh(now) || explicitExit != main || heldExitCode != 0 || protectedOrUnknown ||
                signalMs < start || signalMs > now || (exitAt == -1
                    ? now - signalMs > 1500 : signalMs != exitAt || now - last > 6500))
                return state = CohortState.Retained;
            exitAt = signalMs;
            last = now;
            return state = witness.Observe(now - start, remaining, heldExitCode) switch
            {
                DepartureStage.Empty => CohortState.AlreadyEmpty,
                DepartureStage.Candidate => CohortState.ReviewSingle,
                DepartureStage.Closing or DepartureStage.Verifying => CohortState.Settling,
                _ => CohortState.Retained
            };
        }
    }

    public DeskPin? TakeForReview(long now, DeskPin[]? current, bool protectedOrUnknown)
    {
        lock (gate)
        {
            bool matched = state == CohortState.ReviewSingle && Fresh(now) && now - last < 1000 &&
                !protectedOrUnknown && current is [var only] && only == child;
            if (state is CohortState.ReviewSingle or CohortState.Watching or CohortState.Settling)
                state = matched ? CohortState.Spent : CohortState.Retained;
            return matched ? child : null;
        }
    }
}

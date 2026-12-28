namespace BTM.Core;

public enum TransferMove { Start, Pause, Resume, Finish }
public sealed record TransferStep(int Slot, TransferMove Move);
public sealed record TransferPoint(int Slot, TransferState State, long Received, long Total, bool Verified);
public sealed record TransferObservation(long Ms, TransferPoint[] Points);
public sealed record TransferVerdict(string State, int Compared, int[] Counterexamples)
{
    public bool ActionAuthorized => false;
}

// Offline only. A bounded proposal describes two synthetic transfers, never a host command or URL.
public static class TransferExperiment
{
    private static TransferState[][]? Expected(TransferStep[] proposal)
    {
        if (proposal is not { Length: >= 4 and <= 12 }) return null;
        var states = new List<TransferState>();
        var expected = new List<TransferState[]>();
        foreach (var step in proposal)
        {
            if (step is not { Slot: 0 or 1 }) return null;
            if (step.Move == TransferMove.Start && step.Slot == states.Count) states.Add(TransferState.Active);
            else if (step.Slot >= states.Count) return null;
            else
            {
                var next = (states[step.Slot], step.Move) switch
                {
                    (TransferState.Active, TransferMove.Pause) => TransferState.Paused,
                    (TransferState.Paused, TransferMove.Resume) => TransferState.Active,
                    (TransferState.Active, TransferMove.Finish) => TransferState.Complete,
                    _ => TransferState.Unknown
                };
                if (next == TransferState.Unknown) return null;
                states[step.Slot] = next;
            }
            expected.Add([.. states]);
        }
        return states is [TransferState.Complete, TransferState.Complete] ? [.. expected] : null;
    }

    public static bool IsBounded(TransferStep[] proposal) => Expected(proposal) != null;

    // No free-form values, host identifiers, or commands. Fingerprint the complete normalized prediction.
    public static byte[] Compile(TransferStep[] proposal)
    {
        if (proposal is not { Length: >= 4 and <= 12 }) throw new InvalidDataException();
        var steps = proposal.ToArray();
        var predictions = Expected(steps) ?? throw new InvalidDataException();
        var normalized = new { Schema = 1, Steps = steps, Expected = predictions, ActionAuthorized = false };
        return System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(normalized);
    }

    public static TransferVerdict Review(TransferStep[] proposal, TransferObservation[] observations)
    {
        var expected = Expected(proposal);
        if (expected == null || observations == null || observations.Length != expected.Length) return new("incomplete", 0, []);
        long last = -1;
        TransferPoint[] prior = [];
        var examples = new List<int>();
        for (int i = 0; i < observations.Length; ++i)
        {
            var frame = observations[i];
            if (frame?.Points == null || frame.Ms <= last || frame.Ms > 120000 || frame.Points.Length != expected[i].Length)
                return new("incomplete", i, []);
            for (int j = 0; j < frame.Points.Length; ++j)
            {
                var p = frame.Points[j];
                if (p == null || p.Slot != j || p.State != expected[i][j] || p.Total is <= 0 or > 8388608 ||
                    p.Received <= 0 || p.Received > p.Total || p.Verified != (p.State == TransferState.Complete) ||
                    p.Verified != (p.Received == p.Total)) return new("mismatch", i, []);
                if (j >= prior.Length) continue;
                var old = prior[j];
                if (p.Total != old.Total || p.Received < old.Received ||
                    (old.State == TransferState.Paused && p.State == TransferState.Paused && old.Received != p.Received))
                    return new("mismatch", i, []);
            }
            if (proposal[i].Move == TransferMove.Finish && frame.Points.Length == 2 &&
                frame.Points.Any(p => p.State == TransferState.Paused)) examples.Add(i + 1);
            prior = frame.Points;
            last = frame.Ms;
        }
        return new(examples.Count == 0 ? "control" : "counterexample", observations.Length, [.. examples]);
    }
}

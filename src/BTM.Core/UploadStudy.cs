namespace BTM.Core;

public sealed record UploadFrame(int Index, int Ms, bool Sent, int Bytes, int Verified, bool Done, int Status, string Receipt);
public sealed record UploadFinding(int Index, int PendingMs, string Outcome);
public sealed record UploadStudy(string State, UploadFinding[] Findings)
{
    public bool ActionAuthorized => false;
    public bool IdleConfirmed => false;

    // Controlled loopback protocol only. Receipt matching and body verification are host observations.
    public static UploadStudy Review(UploadFrame[] frames)
    {
        if (frames is not { Length: 12 } || frames.Any(f => f == null)) throw new InvalidDataException();
        var results = new List<UploadFinding>();
        for (int i = 0; i < 4; i++)
        {
            var group = frames[(3 * i)..(3 * i + 3)];
            var final = group[2];
            if (group.Any(f => f.Index != i || f.Ms is < 0 or > 12000 || !f.Sent ||
                    f.Bytes != 1048576 || f.Verified != f.Bytes) ||
                group.Take(2).Any(f => f.Done || f.Status != 0 || f.Receipt != "none") ||
                !final.Done || group[1].Ms - group[0].Ms < 1200 || final.Ms <= group[1].Ms)
                throw new InvalidDataException();
            var outcome = (final.Status, final.Receipt) switch
            {
                (201, "match") => "acknowledged",
                (201, "mismatch") => "conflict",
                (202, "none") => "accepted-pending",
                (503, "none") => "unavailable",
                _ => throw new InvalidDataException()
            };
            results.Add(new(i, group[1].Ms - group[0].Ms, outcome));
        }
        return new(results.Select(r => r.Outcome).Distinct().Count() == 4 ? "contrast" : "incomplete-contrast", [.. results]);
    }
}

using BTM.Core;
using System.Text.Json;

namespace BTM.App;

internal sealed record CatalogIntake(IntakeReview Review, TaskEvidence Evidence, ActivityReview Activity)
{
    private static CatalogIntake Unknown() => new(new("unknown", "retain", "incomplete"), new(AudioFact.Unknown), new(ActivityState.Unknown, "incomplete"));

    internal static async Task<CatalogIntake> Inspect(DeskRow row)
    {
        if (!row.Current || row.Root == null) return Unknown();
        try
        {
            return await Task.Run(() =>
            {
                var session = Guid.NewGuid();
                long start = Environment.TickCount64;
                var audio = row.Pins.Length == 0 ? new TaskEvidence(AudioFact.Unknown) : AudioActivity.Check(row);
                var now = CatalogRuntime.Refresh(row);
                bool missing = row.Profile.Tree?.Select(row.Pins) != null && row.VerifiedRoot == null && row.Witness == null;
                long end = Environment.TickCount64;
                if (end - start >= ActivityReview.MaxAgeMs || (row.Pins.Length > 0 && QuietReview.Compare(row.Pins, now.Pins) != "same-sample"))
                    audio = new(AudioFact.Unknown);
                return new CatalogIntake(IntakeReview.Inspect(row.Pins, now.Pins, missing, audio), audio,
                    ActivityReview.FromAudio(session, end, session, start, audio));
            }).WaitAsync(TimeSpan.FromSeconds(12));
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return Unknown(); }
    }

    internal static int Report(string id)
    {
        using var output = new StreamWriter(Console.OpenStandardOutput());
        try
        {
            var profile = CatalogRuntime.Load().Profiles.Single(p => p.Id == id);
            var row = CatalogRuntime.Inspect(profile);
            var result = Inspect(row).GetAwaiter().GetResult();
            var mark = CatalogKeep.Read(profile);
            var activity = mark is { Blocked: true, Readable: true, ChangedVersion: false }
                ? new ActivityReview(ActivityState.BackgroundRequired, "user") : result.Activity;
            output.WriteLine(JsonSerializer.Serialize(new { result.Review.State, result.Review.Reason, result.Review.Next,
                Activity = activity.State.ToString(), ActivityReason = activity.Reason,
                Protected = mark.Blocked, PolicyReadable = mark.Readable, PolicyChanged = mark.ChangedVersion,
                result.Review.CanStartPolicy, result.Review.ActionAuthorized, Audio = result.Evidence.Audio.ToString(),
                InitialCount = row.Current ? row.Pins.Length : (int?)null }));
            return result.Review.State == "unknown" ? 1 : 0;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            output.WriteLine("{\"State\":\"unknown\",\"ActionAuthorized\":false}");
            return 1;
        }
    }
}

using BTM.Core;
using System.Text.Json;

namespace BTM.App;

internal sealed record CatalogIntake(IntakeReview Review, TaskEvidence Evidence)
{
    private static CatalogIntake Unknown() => new(new("unknown", "retain", "incomplete"), new(AudioFact.Unknown));

    internal static async Task<CatalogIntake> Inspect(DeskRow row)
    {
        if (!row.Current || row.Root == null) return Unknown();
        try
        {
            return await Task.Run(() =>
            {
                var audio = row.Pins.Length == 0 ? new TaskEvidence(AudioFact.Unknown) : AudioActivity.Check(row);
                var now = CatalogRuntime.Refresh(row);
                bool missing = row.Profile.Tree?.Select(row.Pins) != null && row.VerifiedRoot == null && row.Witness == null;
                return new CatalogIntake(IntakeReview.Inspect(row.Pins, now.Pins, missing, audio), audio);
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
            output.WriteLine(JsonSerializer.Serialize(new { result.Review.State, result.Review.Reason, result.Review.Next,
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

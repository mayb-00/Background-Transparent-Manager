using BTM.Core;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BTM.App;

internal static class PreferenceReplay
{
    private sealed record TransferTrial(TransferStep[] Steps, TransferObservation[] Frames);

    internal static int Report(bool transfer = false, bool plan = false, bool upload = false)
    {
        using var writer = new StreamWriter(Console.OpenStandardOutput());
        try
        {
            if (!Console.IsInputRedirected) return 2;
            using var input = Console.OpenStandardInput();
            var bytes = new byte[16385];
            int length = input.ReadAtLeast(bytes, bytes.Length, false);
            if (length == bytes.Length) throw new InvalidDataException();
            var options = new JsonSerializerOptions
            {
                AllowDuplicateProperties = false, RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true,
                UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, MaxDepth = transfer ? 6 : 4
            };
            if (upload)
            {
                options.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
                var observations = JsonSerializer.Deserialize<UploadFrame[]>(bytes.AsSpan(0, length), options) ?? throw new InvalidDataException();
                var study = UploadStudy.Review(observations);
                writer.WriteLine(JsonSerializer.Serialize(study));
                return study.State == "contrast" ? 0 : 1;
            }
            if (plan)
            {
                var steps = JsonSerializer.Deserialize<TransferStep[]>(bytes.AsSpan(0, length), options) ?? throw new InvalidDataException();
                var payload = TransferExperiment.Compile(steps);
                var digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(payload));
                writer.WriteLine(JsonSerializer.Serialize(new { Plan = JsonSerializer.Deserialize<JsonElement>(payload), Digest = digest, ActionAuthorized = false }));
                return 0;
            }
            if (transfer)
            {
                var trial = JsonSerializer.Deserialize<TransferTrial>(bytes.AsSpan(0, length), options) ?? throw new InvalidDataException();
                var result = TransferExperiment.Review(trial.Steps, trial.Frames);
                writer.WriteLine(JsonSerializer.Serialize(result));
                return result.State is "control" or "counterexample" ? 0 : 1;
            }
            var frames = JsonSerializer.Deserialize<PreferenceFrame[]>(bytes.AsSpan(0, length), options);
            if (frames == null || frames.Any(f => f == null || f.Sample == null)) throw new InvalidDataException();
            var verdict = PreferenceCourse.Review(frames);
            writer.WriteLine(JsonSerializer.Serialize(verdict));
            return verdict.State == "retain" ? 1 : 0;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            writer.WriteLine(upload ? JsonSerializer.Serialize(new UploadStudy("invalid", [])) :
                transfer || plan ? JsonSerializer.Serialize(new TransferVerdict("invalid", 0, [])) :
                JsonSerializer.Serialize(new CourseVerdict("invalid", "research.stop")));
            return 2;
        }
    }
}

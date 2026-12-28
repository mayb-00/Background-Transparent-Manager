using BTM.Core;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BTM.App;

internal static class PreferenceReplay
{
    internal static int Report()
    {
        using var writer = new StreamWriter(Console.OpenStandardOutput());
        try
        {
            if (!Console.IsInputRedirected) return 2;
            using var input = Console.OpenStandardInput();
            var bytes = new byte[16385];
            int length = input.ReadAtLeast(bytes, bytes.Length, false);
            if (length == bytes.Length) throw new InvalidDataException();
            var frames = JsonSerializer.Deserialize<PreferenceFrame[]>(bytes.AsSpan(0, length), new JsonSerializerOptions
            {
                AllowDuplicateProperties = false, RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true,
                UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, MaxDepth = 4
            });
            if (frames == null || frames.Any(f => f == null || f.Sample == null)) throw new InvalidDataException();
            var verdict = PreferenceCourse.Review(frames);
            writer.WriteLine(JsonSerializer.Serialize(verdict));
            return verdict.State == "retain" ? 1 : 0;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            writer.WriteLine(JsonSerializer.Serialize(new CourseVerdict("invalid", "research.stop")));
            return 2;
        }
    }
}

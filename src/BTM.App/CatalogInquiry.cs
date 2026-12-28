using BTM.Core;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BTM.App;

internal static class CatalogInquiry
{
    internal static int Report(string id, bool replay)
    {
        using var output = new StreamWriter(Console.OpenStandardOutput());
        try
        {
            var catalog = CatalogRuntime.Load();
            if (catalog.Schema is not (2 or 3)) throw new InvalidDataException();
            var profile = catalog.Profiles.Single(p => p.Id == id);
            InquiryHistory? history = null;
            if (replay)
            {
                if (!Console.IsInputRedirected) throw new InvalidDataException();
                var bytes = new byte[16385];
                using var input = Console.OpenStandardInput();
                int length = input.ReadAtLeast(bytes, bytes.Length, false);
                if (length == bytes.Length) throw new InvalidDataException();
                history = JsonSerializer.Deserialize<InquiryHistory>(bytes.AsSpan(0, length), new JsonSerializerOptions
                {
                    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, MaxDepth = 4,
                    RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true, AllowDuplicateProperties = false
                }) ?? throw new InvalidDataException();
            }
            var plan = TaskInquiry.Plan(profile, history);
            output.WriteLine(JsonSerializer.Serialize(plan));
            return plan.Questions.All(q => q.Methods.Length == 0) ? 1 : 0;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            output.WriteLine(JsonSerializer.Serialize(new { State = "unavailable", ActionAuthorized = false }));
            return 2;
        }
    }
}

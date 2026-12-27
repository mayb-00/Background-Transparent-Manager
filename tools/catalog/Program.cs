using System.Text.Json;

// The audit path runs the same checks, but never creates an output folder or a key.
if (args.Length != 2) return 2;
bool audit = args[0] == "--audit";
if (!audit && (Directory.Exists(args[1]) || File.Exists(args[1]))) return 2;
var review = new Review();
try
{
    byte[] data = review.Check(audit ? args[1] : args[0]);
    if (audit)
    {
        Console.WriteLine(JsonSerializer.Serialize(new { State = "checked", Mode = "synthetic", review.Results, ActionAuthorized = false }));
        return 0;
    }
    review.Stage = "seal";
    EditionWriter.Publish(data, args[1], Console.WriteLine);
    return 0;
}
catch (Exception e) when (e is not OutOfMemoryException)
{
    Console.Error.WriteLine(JsonSerializer.Serialize(new { State = "rejected", review.Stage, review.Index, ActionAuthorized = false }));
    return 1;
}

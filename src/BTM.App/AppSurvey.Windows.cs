using System.Text;
using System.Text.Json;

namespace BTM.App;

internal static partial class AppSurvey
{
    internal static Row[] Scan(CancellationToken token)
    {
        var rows = new List<Row>();
        foreach (var slot in Slots)
        {
            token.ThrowIfCancellationRequested();
            rows.Add(Inspect(slot, StudyInventory.Roots, StudyInventory.CheckPath, StudyInventory.Generate, StudyInventory.Read));
        }
        return [.. rows];
    }
    internal static int Run(string[] args)
    {
        if (args is not ["--survey-apps"]) return 2;
        using var stream = Console.OpenStandardOutput();
        if (stream == Stream.Null) return 2;
        using var output = new StreamWriter(stream, new UTF8Encoding(false));
        var rows = Scan(CancellationToken.None);
        var counts = Enum.GetValues<Result>().ToDictionary(x => x.ToString(), x => rows.Count(r => r.Result == x));
        bool incomplete = rows.Any(r => r.Result is Result.Ambiguous or Result.Unverified);
        output.WriteLine(JsonSerializer.Serialize(new { schema = 1, slots = rows.Length, incomplete, counts }));
        return incomplete ? 1 : 0;
    }
}

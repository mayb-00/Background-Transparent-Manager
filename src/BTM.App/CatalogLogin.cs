using BTM.Core;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BTM.App;

internal static class CatalogLogin
{
    private sealed record Hint(string Id, string Version, string Digest, string Map, string Route);

    private static string? Route(OfflineProfile profile)
    {
        try
        {
            using var stream = typeof(CatalogLogin).Assembly.GetManifestResourceStream("BTM.Login.routes");
            if (stream == null || stream.Length > 65536) return null;
            var routes = JsonSerializer.Deserialize<Hint[]>(stream, new JsonSerializerOptions
            {
                RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true,
                UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, AllowDuplicateProperties = false
            });
            if (routes is not { Length: > 0 and <= 64 } || routes.Any(r => r == null ||
                string.IsNullOrWhiteSpace(r.Route) || r.Route.Length > 160 || r.Route.Any(char.IsControl)) ||
                routes.DistinctBy(r => r.Id).Count() != routes.Length) return null;
            return routes.SingleOrDefault(r => r.Id == profile.Id && r.Version == profile.ReviewedVersion &&
                r.Digest == profile.Images[0].Digest && r.Map == profile.MapDigest)?.Route;
        }
        catch (JsonException) { return null; }
    }

    private static (LoginEvidence Evidence, string? Hint) Check(OfflineProfile profile)
    {
        CatalogDrift.Inspect(profile, out string? root);
        if (root == null) return (new(LoginSignal.Unknown, 0), null);
        var first = CatalogDesk.ReadLogin(profile, root);
        var last = CatalogDesk.ReadLogin(profile, root);
        return (first == last ? first : new(LoginSignal.Unknown, 0), Route(profile));
    }

    internal static string Describe(OfflineProfile profile)
    {
        var (evidence, route) = Check(profile);
        return "Windows · 当前用户登录项（Run）\n" + evidence.Summary +
            (evidence.Matches > 0 ? $"（匹配 {evidence.Matches} 项）" : "") +
            "\n\n应用原生设置 · 当前值未读取\n" + (route == null ? "当前无法提供已核对的设置路径。" :
                $"历史路径（{profile.ReviewedVersion}）：{route}") +
            "\n\n只读核对，不修改设置。登记不代表登录时实际启动；没有直接匹配也不能排除服务、计划任务或其他启动方式。";
    }

    internal static int Report(string id)
    {
        try
        {
            var profile = CatalogRuntime.Load().Profiles.Single(p => p.Id == id);
            var (evidence, route) = Check(profile);
            Console.WriteLine(JsonSerializer.Serialize(new { Signal = evidence.Signal.ToString(), evidence.Matches,
                HasRoute = route != null, NativeValueRead = false, LaunchVerified = false, ActionAuthorized = false }));
            return evidence.Signal == LoginSignal.Unknown ? 1 : 0;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return 2; }
    }
}

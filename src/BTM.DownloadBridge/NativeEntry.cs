namespace BTM.DownloadBridge;

// Only for an explicitly provisioned, short-lived worker experiment. No registration or command dispatch.
internal static class NativeEntry
{
    internal static bool Allows(string[] args, string extensionId, DateTimeOffset now, DateTimeOffset started)
    {
        if (now < started || now - started >= TimeSpan.FromMinutes(2) || extensionId.Length != 32 ||
            extensionId.Any(c => c is < 'a' or > 'p')) return false;
        return args is [var origin, "--parent-window=0"] &&
            origin.Equals($"chrome-extension://{extensionId}/", StringComparison.Ordinal);
    }
}

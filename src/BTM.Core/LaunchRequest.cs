namespace BTM.Core;

public static class LaunchRequest
{
    public static bool IsAppId(string? value) => value is { Length: > 0 and <= 48 } &&
        IsAlphanumeric(value[0]) && value.All(c => IsAlphanumeric(c) || c == '-');

    public static bool Matches(string[] args, string? registeredId) =>
        args is ["--launch", var appId] && IsAppId(appId) && appId == registeredId;

    private static bool IsAlphanumeric(char c) => c is >= 'a' and <= 'z' or >= '0' and <= '9';
}

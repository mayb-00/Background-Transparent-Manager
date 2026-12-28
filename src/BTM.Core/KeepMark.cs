namespace BTM.Core;

// Only a veto. A fresh generation on release invalidates pending confirmations in other windows.
public sealed record KeepMark
{
    public string? Value { get; }
    public bool Blocked { get; }
    public bool Readable { get; }
    public bool ChangedVersion { get; }
    public bool ActionAuthorized => false;
    private KeepMark(string? value, bool blocked, bool readable, bool changed = false) =>
        (Value, Blocked, Readable, ChangedVersion) = (value, blocked, readable, changed);

    public static KeepMark Read(string? value, string binding, bool complete)
    {
        static bool Digest(string s) => s.Length == 64 && s.All(char.IsAsciiHexDigit);
        if (!complete || !Digest(binding)) return new(null, true, false);
        if (value == null) return new(null, false, true);
        if (value.Split(':') is not ["1", "keep" or "release", var stamp, var token] parts ||
            !Digest(stamp) || token.Length != 32 || !Guid.TryParseExact(token, "N", out var id) || id == Guid.Empty)
            return new(null, true, false);
        return new(value, parts[1] == "keep" || stamp != binding, true, stamp != binding);
    }

    public string Next(string binding)
    {
        if (!Readable || Read(Value, binding, true) != this) throw new InvalidOperationException();
        return $"1:{(Blocked ? "release" : "keep")}:{binding}:{Guid.NewGuid():N}";
    }

    public bool StillUnblocked(KeepMark? prior) => !Blocked && Readable && prior == this;
}

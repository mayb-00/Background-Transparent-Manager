namespace BTM.Core;

public enum StudyMatch { Unknown, Changed, Same }

public sealed record StudyPin(string Entry, string Image, string? Resource, string? ResourceHash)
{
    public bool Valid()
    {
        if (!Relative(Entry) || !Entry.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !Digest(Image))
            return false;
        if (Resource is null) return ResourceHash is null;
        return Digest(ResourceHash) && Relative(Resource) &&
            Resource.StartsWith(Entry[..(Entry.IndexOf('/') + 1)], StringComparison.OrdinalIgnoreCase) &&
            (Resource.EndsWith(".ja", StringComparison.OrdinalIgnoreCase) ||
             Resource.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ||
             Resource.EndsWith(".jar", StringComparison.OrdinalIgnoreCase));
    }

    public StudyMatch Compare(string expectedVersion, string? actualVersion, string? image, string? resourceHash)
    {
        if (!Valid() || !FourParts(expectedVersion) || !FourParts(actualVersion) || !Digest(image) ||
            (Resource is null ? resourceHash is not null : !Digest(resourceHash)))
            return StudyMatch.Unknown;
        return expectedVersion == actualVersion && Image == image && ResourceHash == resourceHash
            ? StudyMatch.Same : StudyMatch.Changed;
    }

    private static bool Digest(string? value) => value is { Length: 64 } && value.All(char.IsAsciiHexDigitLower);

    private static bool FourParts(string? version) => version?.Split('.') is { Length: 4 } parts &&
        parts.All(part => part.Length is > 0 and <= 5 && part.All(char.IsAsciiDigit) && ushort.TryParse(part, out _)) &&
        parts.Any(part => part.Any(c => c != '0'));

    private static bool Relative(string? path) => path?.Split('/') is { Length: >= 2 } parts && parts.All(Segment);

    private static bool Segment(string part)
    {
        if (part.Length == 0 || part[0] is '.' or ' ' || part[^1] is '.' or ' ' ||
            !part.All(c => char.IsAsciiLetterOrDigit(c) || c is ' ' or '.' or '_' or '-'))
            return false;

        // Windows recognizes devices even with spaces before the first extension.
        string stem = part.Split('.', 2)[0].TrimEnd(' ').ToUpperInvariant();
        return stem is not ("CON" or "PRN" or "AUX" or "NUL") &&
            !(stem.Length == 4 && stem[..3] is "COM" or "LPT" && char.IsAsciiDigit(stem[3]));
    }
}

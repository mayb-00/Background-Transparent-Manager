using System.Security.Cryptography;

namespace BTM.Core;

// Physical pixels, right and bottom exclusive. No desktop access in this layer.
public readonly record struct PixelBox(int Left, int Top, int Right, int Bottom)
{
    public bool Valid => Left < Right && Top < Bottom;
    public bool Contains(PixelBox other) => Valid && other.Valid && Left <= other.Left && Top <= other.Top &&
        Right >= other.Right && Bottom >= other.Bottom;
    public bool Overlaps(PixelBox other) => Left < other.Right && Top < other.Bottom &&
        Right > other.Left && Bottom > other.Top;
}

// Host rotates Window on any instance, owner or surface change. Binding includes the reviewed version and layout.
public sealed record VisualSurface(Guid Window, Guid Binding, PixelBox Bounds, int Dpi);
public sealed record VisualCheck(VisualSurface Surface, long Ms, bool Verified, PixelBox[] Above);
public sealed record VisualResult(bool Matched)
{
    public bool ActionAuthorized => false;
    public bool IdleConfirmed => false;
}

public sealed class VisualReference
{
    private readonly byte[] digest;
    private readonly VisualSurface expected;
    private readonly PixelBox region;
    private readonly int size;

    public VisualReference(VisualSurface surface, PixelBox region, ReadOnlySpan<byte> reviewedRgb)
    {
        long width = (long)region.Right - region.Left, height = (long)region.Bottom - region.Top;
        if (surface.Window == Guid.Empty || surface.Binding == Guid.Empty || surface.Dpi is < 48 or > 768 ||
            !surface.Bounds.Contains(region) || width > 256 || height > 128 || reviewedRgb.Length != width * height * 3)
            throw new InvalidDataException();
        expected = surface;
        this.region = region;
        size = reviewedRgb.Length;
        digest = SHA256.HashData(reviewedRgb);
    }

    private bool Clear(VisualCheck check) => check is { Verified: true, Ms: >= 0, Above.Length: <= 512 } &&
        check.Surface == expected && check.Above.All(box => box.Valid && !box.Overlaps(region));

    // Trusted synchronous reader fills the supplied RGB24 buffer, returning the number of bytes written.
    public VisualResult Compare(Func<VisualCheck> check, Func<byte[], int> read, Action separate)
    {
        long start = -1, last = -1;
        try
        {
            for (int i = 0; i < 2; i++)
            {
                if (i != 0) separate();
                var before = check();
                if (!Clear(before) || before.Ms < last || i != 0 && (before.Ms - last < 100 ||
                    before.Ms - start >= ActivityReview.MaxAgeMs)) return new(false);
                if (i == 0) start = before.Ms;
                var rgb = new byte[size];
                try
                {
                    if (read(rgb) != size) return new(false);
                    var after = check();
                    if (!Clear(after) || after.Ms < before.Ms || after.Ms - start >= ActivityReview.MaxAgeMs ||
                        !SHA256.HashData(rgb).AsSpan().SequenceEqual(digest)) return new(false);
                    last = after.Ms;
                }
                finally { CryptographicOperations.ZeroMemory(rgb); }
            }
            return new(true);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return new(false); }
    }
}

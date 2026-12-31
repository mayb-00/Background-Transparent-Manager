namespace BTM.Core;

/// <summary>One offline brake per application. A false result never authorizes an action.</summary>
public sealed class ReturnBrake
{
    private const int MaxIdentities = 1024;
    private const int MaxIdentityLength = 1024;
    private long? lastSample;
    private long? olderReturn, latestReturn;
    // null: no trusted presence yet; empty: observed absence after presence.
    private HashSet<string>? previous;

    public bool Locked { get; private set; }

    public bool Observe(long nowMs, string[]? identities, bool paused)
    {
        if (Locked) return true;

        if (nowMs < 0 || nowMs < lastSample)
        {
            // Timestamps from different clock epochs cannot share a window.
            Reset();
            return true;
        }

        bool gap = lastSample is long last && nowMs - last > 5_000;
        lastSample = nowMs;
        if (paused || gap || identities is null || identities.Length > MaxIdentities)
        {
            previous = null;
            return true;
        }

        if (identities.Length == 0)
        {
            previous?.Clear();
            return false;
        }

        var current = new HashSet<string>(StringComparer.Ordinal);
        foreach (var identity in identities)
        {
            if (identity is null || identity.Length > MaxIdentityLength || string.IsNullOrWhiteSpace(identity))
            {
                previous = null;
                return true;
            }
            current.Add(identity);
        }

        // Only the two most recent confirmed returns can matter on the next return.
        if (previous is not null && !previous.Overlaps(current))
        {
            Locked = olderReturn is long first && nowMs - first <= 30_000;
            olderReturn = latestReturn;
            latestReturn = nowMs;
        }
        previous = current;
        return Locked;
    }

    public void Reset()
    {
        Locked = false;
        lastSample = olderReturn = latestReturn = null;
        previous = null;
    }
}

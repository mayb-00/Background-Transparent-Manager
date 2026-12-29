namespace BTM.Core;

public enum GuideReading { Unknown, Initial, Alternative, BackAtInitial }

// Reports saved values, not who changed them or what a running app will do.
public sealed class CloseGuide
{
    public CloseMode Initial { get; private set; }
    public CloseMode Alternative => Initial switch
    {
        CloseMode.Confirm => CloseMode.Direct,
        CloseMode.Direct => CloseMode.Confirm,
        _ => CloseMode.Unknown
    };
    private bool sawAlternative;

    public GuideReading Observe(CloseMode saved)
    {
        if (saved is not (CloseMode.Direct or CloseMode.Confirm)) return GuideReading.Unknown;
        if (Initial == CloseMode.Unknown) Initial = saved;
        if (saved == Alternative)
        {
            sawAlternative = true;
            return GuideReading.Alternative;
        }
        return sawAlternative ? GuideReading.BackAtInitial : GuideReading.Initial;
    }
}

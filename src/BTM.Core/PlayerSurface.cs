namespace BTM.Core;

// A candidate for a read-only audio check, never proof of playback or exit.
public static class PlayerSurface
{
    public static bool Candidate(string id, string windowClass, long width, long height, bool minimized)
    {
        if (width <= 0 || height <= 0) return false;
        return id switch
        {
            // The tray menu (242 x 91) and its 2 x 2 focus window share this class.
            // A minimized player can be smaller than the menu; do not lose that case.
            "qqlive" => windowClass == "EVO_WidgetWin_0" &&
                (minimized ? width >= 32 && height >= 16 : width >= 320 && height >= 120),
            "iqiyi" => windowClass == "244BF600-9015-42B0-A566-67F4EF764FB6",
            _ => false
        };
    }
}

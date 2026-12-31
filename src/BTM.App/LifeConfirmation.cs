using System.Diagnostics;
using System.Runtime.InteropServices;
using BTM.Core;

namespace BTM.App;

// The native confirmation commits an entire dialog. Never press it on the user's
// behalf. A changed radio button is only a draft until a clean dialog is reopened.
internal sealed record LifeConfirmation(string Host, int Left, int Top, int Width, int Height, string Clean, string Dirty)
{
    [DllImport("user32.dll")] private static extern bool IsWindow(nint h);
    private Rectangle Area => new(Left, Top, Width, Height);

    internal int Index(OfflineProfile profile)
    {
        if (profile.Id != "iqiyi" || Left is < 0 or > 4096 || Top is < 0 or > 4096 ||
            Width is < 60 or > 300 || Height is < 30 or > 150 || Clean == Dirty ||
            !new[] { Host, Clean, Dirty }.All(x => x.Length == 64 && x.All(char.IsAsciiHexDigitUpper)))
            throw new InvalidDataException();
        int index = Enumerable.Range(1, profile.Images.Length - 1).Single(i => profile.Images[i].Digest == Host);
        var image = profile.Images[index];
        if (!Path.GetFileName(image.File).Equals(profile.Images[0].File, StringComparison.OrdinalIgnoreCase) ||
            image.Signer != profile.Images[0].Signer) throw new InvalidDataException();
        return index;
    }

    internal void Check(Process p, nint h, bool clean)
    {
        if (LifeInput.Hash(p, h, Area, null) != (clean ? Clean : Dirty)) throw new InvalidDataException();
    }

    internal nint WaitForReview(Process p, nint old, LifeCard card, string target, Action check)
    {
        Check(p, old, false);
        if (LifeInput.Hash(p, old, card.Area, null) != (target == card.First ? card.Tray : card.Exit))
            throw new InvalidDataException();
        while (true)
        {
            check();
            if (p.HasExited) throw new InvalidDataException();
            nint h = PreferenceSurface.Foreground();
            if (!IsWindow(old) && h != 0 && h != old &&
                PreferenceSurface.GetWindowThreadProcessId(h, out int pid) != 0 && pid == p.Id &&
                PreferenceSurface.Class(h) == card.Class)
            {
                Thread.Sleep(550);
                check();
                Check(p, h, true);
                return h;
            }
            Thread.Sleep(130);
        }
    }
}

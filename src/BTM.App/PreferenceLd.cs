using BTM.Core;

namespace BTM.App;

internal static partial class NativePreference
{
    // The reviewed build's single embedded editor card is dedicated to ldplayer.
    private static Card LdCard => Profile is { Editor: not null } card
        ? card : throw new InvalidOperationException();

    private static string LdValue(CloseMode mode) => mode switch
    {
        CloseMode.Confirm => "confirm",
        CloseMode.Direct => "exit",
        _ => throw new InvalidDataException()
    };

    private static CloseMode LdCurrent(Change change) =>
        change.Restore ? change.Edit.Target : change.Edit.Initial;

    internal static (string Binding, string Value) ReadLd()
    {
        var change = CheckChange(LdCard, null, 0);
        return (change.Edit.Binding, LdValue(LdCurrent(change)));
    }

    // Caller must obtain explicit approval for this binding and transition before calling.
    internal static void SetLd(string binding, string expected, string target, Action enteringWrite)
    {
        long since = Environment.TickCount64;
        var card = LdCard;
        var change = CheckChange(card, null, 0);
        var next = change.Restore ? change.Edit.Initial : change.Edit.Target;
        if (binding != change.Edit.Binding || expected != LdValue(LdCurrent(change)) || target != LdValue(next))
            throw new InvalidOperationException();

        CheckChange(card, change, since, new EditAttempt { EnteringWrite = enteringWrite });
        var after = CheckChange(card, null, 0);
        if (after.Edit != change.Edit || after.NewReceipt || after.Restore == change.Restore || Read(card) != next)
            throw new IOException();
    }
}

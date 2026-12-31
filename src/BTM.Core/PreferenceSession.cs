namespace BTM.Core;

// The host owns the single-writer lease and target identity checks. A receipt
// describes an outstanding change, never a grant to replay one.
public interface IPreferencePort
{
    string App { get; }
    (string Binding, string Value) Read();
    // Validation never arms rollback. Signal dispatch only at the exclusive file
    // commit boundary or after the native input pair was accepted.
    void Set(string binding, string expected, string target, Action validate, Action dispatched);
    byte[]? Pending();
    void Stage(byte[] receipt);
    void Complete(byte[] exact);
}

public sealed record PreferencePreview(string App, string Binding, string Current, PreferenceReceipt? Pending)
{
    public string Next => PreferenceReceipt.IsDisableOnlySlot(App) ? (Current == "on" ? "off" : "on") : Current == "exit" ? App == "ldplayer" ? "confirm" : "tray" : "exit";
    public bool CanApply => Pending == null &&
        ((App, Current) is ("ldplayer", "confirm") or ("douyin", "exit") ||
         (PreferenceReceipt.IsDisableOnlySlot(App) && Current == "on") ||
         (PreferenceReceipt.IsSaveOnlyApp(App) && Current is "tray" or "exit"));
    public string State => Pending?.Inspect(App, Binding, Current) ?? "none";
}

public sealed class PreferenceSession(IPreferencePort port)
{
    public PreferencePreview Read()
    {
        var raw = port.Pending();
        var receipt = raw == null ? null : PreferenceReceipt.Decode(raw);
        var (binding, value) = port.Read();
        var view = new PreferencePreview(port.App, binding, value, receipt);
        // Disable-only slots may only be re-enabled by restoring a matching receipt.
        if (PreferenceReceipt.IsDisableOnlySlot(port.App) && value == "off")
            _ = new PreferenceReceipt(port.App, binding, "on", "off", false, Guid.NewGuid()).Encode();
        else _ = new PreferenceReceipt(port.App, binding, value, view.Next, false, Guid.NewGuid()).Encode();
        return view;
    }

    public PreferencePreview Save(PreferencePreview approved, CancellationToken stop) => Apply(approved, null, stop);

    private PreferencePreview Apply(PreferencePreview approved, Action<PreferenceReceipt>? stagedTrial, CancellationToken stop)
    {
        stop.ThrowIfCancellationRequested();
        if (!approved.CanApply || Read() != approved) throw new InvalidOperationException();
        var receipt = new PreferenceReceipt(port.App, approved.Binding, approved.Current, approved.Next, stagedTrial != null, Guid.NewGuid());
        stop.ThrowIfCancellationRequested();
        byte[] bytes = receipt.Encode();
        port.Stage(bytes);
        bool entered = false;
        try
        {
            var staged = Read();
            if (staged != (approved with { Pending = receipt })) throw new InvalidDataException();
            stop.ThrowIfCancellationRequested();
            port.Set(receipt.Binding, receipt.Original, receipt.Target, () =>
            {
                stop.ThrowIfCancellationRequested();
                if (entered || port.Pending() is not { } raw || !raw.AsSpan().SequenceEqual(bytes)) throw new InvalidDataException();
            }, () =>
            {
                entered = true;
                stagedTrial?.Invoke(receipt);
            });
        }
        finally
        {
            // No dispatch: a concurrent change is not ours to revert.
            if (!entered) port.Complete(bytes);
        }
        if (!entered) throw new InvalidOperationException();
        var after = Read();
        if (after.Pending != receipt || after.State != "changed") throw new InvalidDataException();
        return after;
    }

    public PreferencePreview Restore(PreferencePreview approved)
    {
        if (approved.Pending is not { } receipt || Read() != approved || approved.State is not ("original" or "changed"))
            throw new InvalidOperationException();
        if (approved.State == "changed") port.Set(receipt.Binding, receipt.Target, receipt.Original, () =>
        {
            if (port.Pending() is not { } raw || !raw.AsSpan().SequenceEqual(receipt.Encode())) throw new InvalidDataException();
        }, () => { });
        var result = Read();
        if (result.Pending != receipt || result.State != "original") throw new InvalidDataException();
        port.Complete(receipt.Encode());
        return result with { Pending = null };
    }

    public void Experiment(PreferencePreview approved, Action<PreferencePreview, CancellationToken> observe,
        Action beginRecovery, Action<PreferencePreview> restored, CancellationToken stop)
    {
        if (approved.Pending != null || PreferenceReceipt.IsDisableOnlySlot(approved.App) || PreferenceReceipt.IsSaveOnlyApp(approved.App)) throw new InvalidOperationException();
        PreferenceReceipt? trial = null;
        try
        {
            var changed = Apply(approved, item => trial = item, stop);
            stop.ThrowIfCancellationRequested();
            observe(changed, stop);
        }
        finally
        {
            // Even if a native write reported an error, it may have taken effect.
            // Only recover the exact receipt created by this experiment.
            if (trial != null)
            {
                beginRecovery();
                var current = Read();
                if (current.Pending != trial) throw new InvalidDataException();
                restored(Restore(current));
            }
        }
    }
}

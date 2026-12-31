namespace BTM.Core;

// Called only after final validation. An indeterminate return is not proof of no input.
public static class NativeInputPair
{
    public static void Send(Func<uint> sendPair, Func<uint> release, Action dispatched)
    {
        ArgumentNullException.ThrowIfNull(sendPair);
        ArgumentNullException.ThrowIfNull(release);
        ArgumentNullException.ThrowIfNull(dispatched);
        uint sent;
        try { sent = sendPair(); }
        catch
        {
            dispatched();
            throw;
        }
        if (sent == 0) throw new InvalidDataException();
        if (sent == 1)
        {
            try { dispatched(); }
            finally
            {
                if (release() != 1) throw new IOException("未确认鼠标抬起，请检查鼠标状态和恢复记录。");
            }
            throw new InvalidDataException();
        }
        dispatched();
        if (sent != 2) throw new InvalidDataException();
    }
}

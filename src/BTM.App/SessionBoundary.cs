using System.ComponentModel;
using System.Runtime.InteropServices;

namespace BTM.App;

// A hidden top-level window receives power broadcasts and session notifications
// for our own Windows session only. Never cancel the reusable main-form lifetime.
internal sealed class SessionBoundary : NativeWindow, IDisposable
{
    [DllImport("wtsapi32.dll", SetLastError = true)]
    private static extern bool WTSRegisterSessionNotification(IntPtr window, uint flags);
    [DllImport("wtsapi32.dll")]
    private static extern bool WTSUnRegisterSessionNotification(IntPtr window);

    private readonly CancellationTokenSource source;
    private bool registered;
    internal CancellationToken Token => source.Token;
    internal string? StopEvent { get; private set; }

    internal BTM.Core.ExitIntent? Intent { get; init; }
    internal bool AllowShortSuspend { get; init; }
    private bool suspended, automatic;
    private DateTimeOffset sleepTime;
    internal bool UsedPowerPause { get; private set; }
    private readonly BTM.Core.LockProbe? probe;

    private readonly BTM.Core.LockResume? resume;

    internal SessionBoundary(CancellationToken parent, BTM.Core.LockProbe? probe = null, BTM.Core.LockResume? resume = null)
    {
        this.probe = probe;
        this.resume = resume;
        source = CancellationTokenSource.CreateLinkedTokenSource(parent);
        try
        {
            CreateHandle(new CreateParams());
            if (!WTSRegisterSessionNotification(Handle, 0)) // NOTIFY_FOR_THIS_SESSION
                throw new InvalidOperationException("无法监听当前桌面会话，未启动应用。请稍后重试。",
                    new Win32Exception(Marshal.GetLastWin32Error()));
            registered = true;
        }
        catch { Dispose(); throw; }
    }

    protected override void WndProc(ref Message m)
    {
        if (registered && ObservationLifetime.Interruption(m.Msg, m.WParam) is { } reason)
        {
            Intent?.Revoke();
            if (source.IsCancellationRequested) probe?.Interrupt();
            else if (reason == "power-suspend" && AllowShortSuspend && !suspended && resume?.TryPause(power: true) == true)
            {
                suspended = UsedPowerPause = true;
                sleepTime = DateTimeOffset.UtcNow;
            }
            else if (reason == "power-resume" && suspended && DateTimeOffset.UtcNow >= sleepTime &&
                DateTimeOffset.UtcNow - sleepTime < TimeSpan.FromSeconds(60) && m.WParam == 18 && !automatic)
                automatic = true; // automatic wake alone never resumes observation
            else if (reason == "power-resume" && suspended && automatic && m.WParam == 7 &&
                DateTimeOffset.UtcNow >= sleepTime && DateTimeOffset.UtcNow - sleepTime < TimeSpan.FromSeconds(60))
            {
                suspended = false;
                resume!.Unlock();
            }
            else if (reason != "session-lock" || resume?.TryPause() != true)
            {
                StopEvent = "observation-stop-request " + reason;
                if (reason == "session-lock") probe?.Lock();
                source.Cancel();
            }
        }
        else if (registered && m.Msg == 0x02B1 && m.WParam == 8) // WTS_SESSION_UNLOCK
        {
            probe?.Unlock();
            if (suspended)
            {
                StopEvent = "observation-stop-request power-suspend";
                source.Cancel();
            }
            else resume?.Unlock();
        }
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        if (registered)
        {
            registered = false;
            if (Handle != IntPtr.Zero) WTSUnRegisterSessionNotification(Handle);
        }
        if (Handle != IntPtr.Zero) DestroyHandle();
        source.Dispose();
    }
}

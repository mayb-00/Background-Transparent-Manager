namespace BTM.Core;

// Offline research evidence. A session is a host-assigned launch generation, not a PID.
public sealed record PreferenceFrame(int Session, PreferenceSample Sample, string Source, string Surface);
public sealed record CourseVerdict(string State, string Next, bool Candidate = false)
{
    public bool ActionAuthorized => false;
}

public static class PreferenceCourse
{
    // Native close choices have no login registration or OS overlay. Do not
    // synthesize the three launches required by the separate startup course.
    public static CourseVerdict ReviewClose(PreferencePreview before, PreferencePreview changed,
        PreferencePreview restored, string observed)
    {
        if (before.CanApply && restored == before && changed.Pending is { Trial: true } receipt &&
            changed.App == before.App && changed.Binding == before.Binding && changed.State == "changed" &&
            receipt.Original == before.Current && receipt.Target == before.Next &&
            (changed.App, observed) is ("ldplayer", "normal-exit") or ("douyin", "minimized-returned"))
            return new("restored-after-observation", "research.verify-reopen");
        return new("retain", "research.stop");
    }

    // The two manual changes bracket independent rereads and fresh application launches.
    private static readonly int[] Generations = [1, 1, 1, 2, 2, 2, 3];
    private static readonly string[] Requests = ["baseline", "restricted", "confirm-restricted", "reopen-restricted",
        "restored", "confirm-restored", "reopen-restored"];

    public static CourseVerdict Review(PreferenceFrame[] frames)
    {
        var stop = new CourseVerdict("retain", "research.stop");
        if (frames.Length > Generations.Length) return stop;
        if (frames.Length == 0) return new("pending", Requests[0]);
        var original = frames[0];
        static bool Digest(string? s) => s is { Length: 64 } && s.All(Uri.IsHexDigit);
        if (!Digest(original.Sample.Identity) || !Digest(original.Sample.Registration)) return stop;
        for (int i = 0; i < frames.Length; i++)
        {
            var frame = frames[i];
            var s = frame.Sample;
            bool on = i == 0 || i >= 4;
            if (frame.Session != Generations[i] || !s.Complete || s.Identity != original.Sample.Identity ||
                s.Overlay != false || s.Enabled != on || s.Registration != (on ? original.Sample.Registration : null) ||
                s.Ms < 0 || (i > 0 && s.Ms <= frames[i - 1].Sample.Ms) || s.Ms - original.Sample.Ms > 3600000 ||
                frame.Source is not ("uia" or "reviewed-crop") || frame.Source != original.Source || !Digest(frame.Surface) ||
                frame.Surface != (on ? original.Surface : frames[1].Surface) || (!on && string.Equals(frame.Surface, original.Surface, StringComparison.OrdinalIgnoreCase))) return stop;
            if (i is 2 or 5 && s.Ms - frames[i - 1].Sample.Ms < 5000) return stop;
        }
        if (frames.Length < Generations.Length) return new("pending", Requests[frames.Length]);
        return PreferenceTrial.Review(original.Sample, frames[1].Sample, frames[2].Sample, frames[4].Sample, frames[5].Sample)
            == PreferenceResult.Restored ? new("restored-after-reopen", "knowledge.propose", true) : stop;
    }
}

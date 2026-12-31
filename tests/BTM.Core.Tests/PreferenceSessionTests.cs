using BTM.Core;
using Xunit;

namespace BTM.Core.Tests;

public class PreferenceSessionTests
{
    private sealed class Port(string app = "ldplayer") : IPreferencePort
    {
        public string App => app;
        public string Binding = new('A', 64);
        public string Current = app == "ldplayer" ? "confirm" : "exit";
        public Action? AfterStage;
        public Action? BeforeDispatch;
        public int Writes;
        public bool FailAfterWrite;
        public byte[]? Raw;
        public (string Binding, string Value) Read() => (Binding, Current);
        public void Set(string binding, string expected, string target, Action validate, Action dispatched)
        {
            Assert.NotNull(Raw);
            Assert.Equal(Binding, binding);
            Assert.Equal(Current, expected);
            validate();
            BeforeDispatch?.Invoke();
            dispatched();
            Current = target;
            Writes++;
            if (FailAfterWrite) { FailAfterWrite = false; throw new IOException(); }
        }
        public byte[]? Pending() => Raw;
        public void Stage(byte[] receipt) { Assert.Null(Raw); Raw = receipt; AfterStage?.Invoke(); }
        public void Complete(byte[] exact) { Assert.Equal(exact, Raw); Raw = null; }
    }

    [Theory]
    [InlineData("ldplayer", "exit")]
    [InlineData("douyin", "tray")]
    public void TrialRestoresDespiteObservationCancellation(string app, string next)
    {
        var port = new Port(app);
        var session = new PreferenceSession(port);
        using var stop = new CancellationTokenSource();
        bool restoring = false, done = false;
        Assert.Throws<OperationCanceledException>(() => session.Experiment(session.Read(), (changed, token) =>
        {
            Assert.Equal(next, changed.Current);
            Assert.True(changed.Pending!.Trial);
            stop.Cancel();
            token.ThrowIfCancellationRequested();
        }, () => restoring = true, result => done = restoring && result.Current == (app == "ldplayer" ? "confirm" : "exit"), stop.Token));
        Assert.True(done);
        Assert.Null(port.Raw);
        Assert.Equal(2, port.Writes);
    }

    [Theory]
    [InlineData("life-bilibili")]
    [InlineData("life-qqmusic")]
    [InlineData("life-netease-music")]
    [InlineData("life-iqiyi")]
    [InlineData("life-qqlive")]
    [InlineData("life-thunder")]
    public void SaveOnlyAppsSupportBothDirectionsButNeverStageTrials(string app)
    {
        foreach (var (original, target) in new[] { ("tray", "exit"), ("exit", "tray") })
        {
            var port = new Port(app) { Current = original, AfterStage = () => Assert.Fail() };
            var session = new PreferenceSession(port);
            var before = session.Read();
            Assert.True(before.CanApply);
            Assert.Throws<InvalidOperationException>(() => session.Experiment(before, (_, _) => Assert.Fail(),
                () => Assert.Fail(), _ => Assert.Fail(), default));
            Assert.Null(port.Raw);
            Assert.Equal(0, port.Writes);

            port.AfterStage = null;
            var changed = session.Save(before, default);
            Assert.Equal(target, changed.Current);
            Assert.False(changed.Pending!.Trial);
            Assert.False(changed.CanApply);
            var reopened = new PreferenceSession(port);
            Assert.Equal(before, reopened.Restore(reopened.Read()));
            Assert.Null(port.Raw);
            Assert.Equal(2, port.Writes);
        }
    }

    [Theory]
    [InlineData("life-thunder-links", "life-thunder")]
    [InlineData("life-bilibili-login", "life-bilibili")]
    public void DisableOnlySlotRequiresItsOwnReceiptToEnable(string slot, string closeSlot)
    {
        var port = new Port(slot) { Current = "off", AfterStage = () => Assert.Fail() };
        var session = new PreferenceSession(port);
        Assert.False(session.Read().CanApply);
        Assert.Throws<InvalidOperationException>(() => session.Save(session.Read(), default));
        port.Current = "on";
        var before = session.Read();
        Assert.Throws<InvalidOperationException>(() => session.Experiment(before, (_, _) => Assert.Fail(),
            () => Assert.Fail(), _ => Assert.Fail(), default));
        Assert.Null(port.Raw);
        Assert.Equal(0, port.Writes);
        port.AfterStage = null;
        var saved = session.Save(before, default);
        Assert.Equal(slot, saved.Pending!.App);
        Assert.Equal("off", saved.Current);
        Assert.Equal("changed", saved.State);
        Assert.Throws<InvalidDataException>(() => (saved.Pending! with { Trial = true }).Encode());
        Assert.Throws<InvalidDataException>(() => (saved.Pending! with { App = closeSlot }).Encode());
        Assert.Throws<InvalidDataException>(() => (saved.Pending! with { Original = "off", Target = "on" }).Encode());
        port.Binding = new('B', 64);
        Assert.Throws<InvalidOperationException>(() => session.Restore(saved));
        Assert.NotNull(port.Raw);
        port.Binding = before.Binding;
        Assert.Equal(before, new PreferenceSession(port).Restore(saved));
        Assert.Equal(2, port.Writes);
        Assert.Null(port.Raw);
    }

    [Theory]
    [InlineData("life-thunder-links", "life-bilibili-login", "off")]
    [InlineData("life-bilibili-login", "life-thunder-links", "off")]
    [InlineData("life-bilibili-login", "life-bilibili", "tray")]
    [InlineData("life-bilibili", "life-bilibili-login", "off")]
    public void ForeignReceiptCannotRestoreEvenWithSameBinding(string source, string slot, string current)
    {
        var origin = new Port(source) { Current = source == "life-bilibili" ? "exit" : "on" };
        var writer = new PreferenceSession(origin);
        writer.Save(writer.Read(), default);
        var port = new Port(slot) { Current = current, Raw = origin.Raw };
        var session = new PreferenceSession(port);
        var view = session.Read();
        Assert.Equal("conflict", view.State);
        Assert.Throws<InvalidOperationException>(() => session.Restore(view));
        Assert.Equal(0, port.Writes);
        Assert.Equal(origin.Raw, port.Raw);
    }

    [Theory]
    [InlineData("life-bilibili-login", "exit")]
    [InlineData("life-bilibili-login", "tray")]
    [InlineData("life-bilibili-login ", "on")]
    [InlineData("life-bilibili-Login", "on")]
    [InlineData("life-bilibili", "on")]
    [InlineData("life-thunder-links", "exit")]
    [InlineData("life-thunder", "on")]
    [InlineData("life-QQmusic", "exit")]
    [InlineData("life-thunder ", "tray")]
    [InlineData("life-netease", "tray")]
    [InlineData("life-bilibili-extra", "exit")]
    [InlineData("life-qqlive", "confirm")]
    public void UnsupportedPreviewsCannotSave(string app, string current)
    {
        var port = new Port(app) { Current = current };
        var session = new PreferenceSession(port);
        var preview = new PreferencePreview(app, port.Binding, current, null);
        Assert.False(preview.CanApply);
        Assert.Throws<InvalidDataException>(() => session.Read());
        Assert.Throws<InvalidOperationException>(() => session.Save(preview, default));
        Assert.Null(port.Raw);
        Assert.Equal(0, port.Writes);
    }

    [Fact]
    public void PreCancelAndStaleApprovalNeverStage()
    {
        var port = new Port();
        var session = new PreferenceSession(port);
        var view = session.Read();
        Assert.Throws<OperationCanceledException>(() => session.Save(view, new(true)));
        port.Current = "exit";
        Assert.Throws<InvalidOperationException>(() => session.Save(view, default));
        Assert.Throws<InvalidOperationException>(() => session.Save(session.Read(), default));
        Assert.Null(port.Raw);
        Assert.Equal(0, port.Writes);
    }

    [Fact]
    public void InterruptedRestoreReconcilesWithoutAThirdWrite()
    {
        var port = new Port { FailAfterWrite = true };
        var session = new PreferenceSession(port);
        Assert.Throws<IOException>(() => session.Save(session.Read(), default));
        var second = new PreferenceSession(port);
        Assert.Equal("changed", second.Read().State);
        port.FailAfterWrite = true;
        Assert.Throws<IOException>(() => second.Restore(second.Read()));
        var third = new PreferenceSession(port);
        Assert.Equal("original", third.Read().State);
        third.Restore(third.Read());
        Assert.Equal(2, port.Writes);
        Assert.Null(port.Raw);
    }

    [Fact]
    public void TrialWriteExceptionStillRestoresButCannotProveEffect()
    {
        var port = new Port { FailAfterWrite = true };
        var session = new PreferenceSession(port);
        Assert.Throws<IOException>(() => session.Experiment(session.Read(), (_, _) => Assert.Fail(), () => { }, _ => { }, default));
        Assert.Equal("confirm", port.Current);
        Assert.Null(port.Raw);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UserChangeBeforeDispatchIsNeverReverted(bool beforeRead)
    {
        var port = new Port();
        if (beforeRead) port.AfterStage = () => port.Current = "exit";
        else port.BeforeDispatch = () => { port.Current = "exit"; throw new InvalidDataException(); };
        var s = new PreferenceSession(port);
        Assert.Throws<InvalidDataException>(() => s.Experiment(s.Read(), (_, _) => Assert.Fail(), AssertNever, _ => Assert.Fail(), default));
        static void AssertNever() => Assert.Fail();
        Assert.Equal(0, port.Writes);
        Assert.Equal("exit", port.Current);
        Assert.Null(port.Raw);
    }

    [Theory]
    [InlineData("ldplayer", "normal-exit")]
    [InlineData("douyin", "minimized-returned")]
    public void SameResearchRouteKeepsReopeningSeparate(string app, string observed)
    {
        var port = new Port(app);
        var s = new PreferenceSession(port);
        var before = s.Read();
        PreferencePreview? temp = null;
        s.Experiment(before, (sample, _) => temp = sample, () => { }, _ => { }, default);
        var result = PreferenceCourse.ReviewClose(before, temp!, s.Read(), observed);
        Assert.Equal("research.verify-reopen", result.Next);
        Assert.False(result.Candidate || result.ActionAuthorized);
        Assert.Equal("retain", PreferenceCourse.ReviewClose(before, temp!, s.Read(), "unknown").State);
        Assert.Equal("retain", PreferenceCourse.ReviewClose(before, temp!, temp!, observed).State);
        port.Current = before.Next;
        Assert.Throws<InvalidOperationException>(() => s.Experiment(s.Read(), (_, _) => Assert.Fail(), () => { }, _ => { }, default));
    }

    [Fact]
    public void ReplacedBindingAndChangedValueBlockOldApproval()
    {
        var port = new Port();
        var session = new PreferenceSession(port);
        var changed = session.Save(session.Read(), default);
        port.Binding = new('B', 64);
        Assert.Equal("conflict", session.Read().State);
        Assert.Throws<InvalidOperationException>(() => session.Restore(session.Read()));
        port.Binding = changed.Binding;
        port.Current = "confirm";
        Assert.Throws<InvalidOperationException>(() => session.Restore(changed));
        Assert.NotNull(port.Raw);
        Assert.Equal(1, port.Writes);
    }
}

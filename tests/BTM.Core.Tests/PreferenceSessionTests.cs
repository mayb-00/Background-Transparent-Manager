using BTM.Core;
using Xunit;

namespace BTM.Core.Tests;

public class PreferenceSessionTests
{
    private sealed class Port(string app = "ldplayer") : IPreferencePort
    {
        public string App => app;
        public string Binding = new('A', 64);
        public string Current = "exit";
        public int Writes;
        public bool FailAfterWrite;
        public byte[]? Raw;
        public (string Binding, string Value) Read() => (Binding, Current);
        public void Set(string binding, string expected, string target)
        {
            Assert.NotNull(Raw);
            Assert.Equal(Binding, binding);
            Assert.Equal(Current, expected);
            Current = target;
            Writes++;
            if (FailAfterWrite) { FailAfterWrite = false; throw new IOException(); }
        }
        public byte[]? Pending() => Raw;
        public void Stage(byte[] receipt) { Assert.Null(Raw); Raw = receipt; }
        public void Complete(byte[] exact) { Assert.Equal(exact, Raw); Raw = null; }
    }

    [Theory]
    [InlineData("ldplayer", "confirm")]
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
        }, () => restoring = true, result => done = restoring && result.Current == "exit", stop.Token));
        Assert.True(done);
        Assert.Null(port.Raw);
        Assert.Equal(2, port.Writes);
    }

    [Fact]
    public void PreCancelAndStaleApprovalNeverStage()
    {
        var port = new Port();
        var session = new PreferenceSession(port);
        var view = session.Read();
        Assert.Throws<OperationCanceledException>(() => session.Save(view, new(true)));
        port.Current = "confirm";
        Assert.Throws<InvalidOperationException>(() => session.Save(view, default));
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
        Assert.Equal("exit", port.Current);
        Assert.Null(port.Raw);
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
        port.Current = "exit";
        Assert.Throws<InvalidOperationException>(() => session.Restore(changed));
        Assert.NotNull(port.Raw);
        Assert.Equal(1, port.Writes);
    }
}

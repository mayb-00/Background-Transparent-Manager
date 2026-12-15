using BTM.Core;
using Xunit;

namespace BTM.Tests;

public class TransactionTests
{
    private static Setting Login => new("2:\"C:\\Example Player\\a.exe\"  --tray", "original-approval");
    private static Setting TaskState => new("enabled", "task-xml");
    private static Setting Auto => new("auto", "service-config");
    private static Plan Plan => Policy.Make("install", Login, TaskState, Auto);
    [Fact]
    public void RecoveryPreviewReflectsOnlyOutstandingWritesInReverseOrder()
    {
        var now = DateTimeOffset.UtcNow;
        var b = new Backup(Plan, now, Phase.Applying, 2, now);
        Assert.Equal([Slot.Scheduled, Slot.Login], Policy.PendingRestore(b).Select(c => c.Slot));
        var retry = b with { Phase = Phase.Restoring, Released = 1 << (int)Slot.Scheduled };
        Assert.Equal(Slot.Login, Assert.Single(Policy.PendingRestore(retry)).Slot);
        Assert.Empty(Policy.PendingRestore(b with { Attempted = 0 }));
        Assert.Contains("重新启用", Policy.DescribeRestore(Plan.Changes[1]));
        Assert.Contains("恢复为自动", Policy.DescribeRestore(Plan.Changes[2]));
    }
    private sealed class Memory : ISettings, IJournal
    {
        public Setting[] Values = [Login, TaskState, Auto];
        public List<Slot> Written = [];
        public Backup? Record;
        public bool Writable = true;
        public Action<Slot>? After;
        public string Owner = "install";
        public string Identity() => Owner;
        public Setting Read(Slot slot) => Values[(int)slot];
        public void Replace(Slot slot, Setting expected, Setting next)
        {
            Assert.NotNull(Record);
            Assert.Contains(slot, Record.Plan.Changes.Take(Record.Attempted).Select(c => c.Slot));
            Assert.Equal(expected, Read(slot));
            Written.Add(slot); Values[(int)slot] = next;
            After?.Invoke(slot);
        }
        public Backup? Load() => Record;
        public void Save(Backup b)
        {
            if (!Writable) throw new IOException();
            Record = b;
        }
        public Transaction Session() => new(this, this);
    }
    [Fact]
    public void BackupPrecedesWriteAndRestoresExactValuesInReverse()
    {
        var m = new Memory(); m.Session().Apply(Plan);
        Assert.Equal(Phase.Managed, m.Record!.Phase);
        Assert.Equal(["absent", "disabled", "manual"], m.Values.Select(v => v.Value));
        Assert.Throws<InvalidOperationException>(() => m.Session().Apply(Plan));
        m.Session().Restore(); m.Session().Restore();
        Assert.Equal(Phase.Restored, m.Record.Phase);
        Assert.Equal(new[] { Login, TaskState, Auto }, m.Values);
        Assert.Equal([Slot.Login, Slot.Scheduled, Slot.Preload, Slot.Preload, Slot.Scheduled, Slot.Login], m.Written);
    }
    [Fact]
    public void NoBackupMeansNoChanges()
    {
        var m = new Memory { Writable = false };
        Assert.Throws<IOException>(() => m.Session().Apply(Plan)); Assert.Empty(m.Written);
    }
    [Fact]
    public void StalePreviewNeverStarts()
    {
        var m = new Memory(); m.Values[1] = TaskState with { Fingerprint = "new" };
        Assert.Throws<InvalidOperationException>(() => m.Session().Apply(Plan));
        Assert.Empty(m.Written); Assert.Null(m.Record);
    }
    [Theory]
    [InlineData(Slot.Login)]
    [InlineData(Slot.Scheduled)]
    [InlineData(Slot.Preload)]
    public void ErrorAfterOsWriteReversesEvenUnacknowledgedChange(Slot fail)
    {
        var m = new Memory();
        m.After = slot => { if (slot == fail) { m.After = null; throw new IOException(); } };
        Assert.Throws<InvalidOperationException>(() => m.Session().Apply(Plan));
        Assert.Equal(new[] { Login, TaskState, Auto }, m.Values);
        Assert.Equal(Phase.Restored, m.Record!.Phase);
    }
    [Fact]
    public void FailedReadbackDoesNotProceedToNextEntry()
    {
        var m = new Memory(); m.After = _ => m.Values[0] = Login;
        Assert.Throws<InvalidOperationException>(() => m.Session().Apply(Plan));
        Assert.Equal([Slot.Login], m.Written); Assert.Equal(Phase.Restored, m.Record!.Phase);
    }
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CrashOnEitherSideOfWriteDoesNotTouchFutureEntries(bool secondWritten)
    {
        var m = new Memory { Record = new(Plan, DateTimeOffset.Now, Phase.Applying, 2, DateTimeOffset.Now) };
        m.Values[0] = Plan.Changes[0].After;
        if (secondWritten) m.Values[1] = Plan.Changes[1].After;
        m.Values[2] = Plan.Changes[2].After; // unrelated concurrent change
        m.Session().Restore(); Assert.Equal(Login, m.Values[0]); Assert.Equal(TaskState, m.Values[1]);
        Assert.DoesNotContain(Slot.Preload, m.Written);
    }
    [Fact]
    public void PartialConflictKeepsBackupButReleasesUnrelatedEntries()
    {
        var m = new Memory(); m.Session().Apply(Plan);
        m.Values[1] = new("disabled", "replacement");
        Assert.Throws<InvalidOperationException>(() => m.Session().Restore());
        Assert.Equal("replacement", m.Values[1].Fingerprint);
        Assert.Equal(Phase.Restoring, m.Record!.Phase);
        Assert.Equal(Login, m.Values[0]); Assert.Equal(Auto, m.Values[2]);
        m.Values[0] = Plan.Changes[0].After; // user changed it again after release
        m.Values[1] = Plan.Changes[1].After;
        m.Session().Restore(); Assert.Equal("absent", m.Values[0].Value); Assert.Equal(TaskState, m.Values[1]);
    }
    [Fact]
    public void ChangedVersionOrUserBlocksRestore()
    {
        var m = new Memory(); m.Session().Apply(Plan); m.Owner = "new-install";
        Assert.Throws<InvalidOperationException>(() => m.Session().Restore()); Assert.Equal(3, m.Written.Count);
    }
    [Fact]
    public void ExistingRestrictionsAreNotTakenOver()
    {
        var p = Policy.Make("install", new("absent", ""), new("disabled", ""), new("manual", ""));
        Assert.Empty(p.Changes); var m = new Memory();
        Assert.Throws<InvalidOperationException>(() => m.Session().Apply(p)); Assert.Null(m.Record);
    }
    [Theory]
    [InlineData(Role.Main, true)]
    [InlineData(Role.Tray, true)]
    [InlineData(Role.Background, false)]
    public void NeverTreatWindowCloseAsExit(Role role, bool blocked)
    {
        var s = new AppSnapshot(DateTimeOffset.Now, "sample", new(Installation.Verified, "root", "1.0", ""), false, [], [new(1, "a", role, "a", "root")], []);
        Assert.Equal(blocked, Policy.Block(s) != null);
        Assert.NotNull(Policy.Block(s with { Warnings = ["unknown"] }));
        Assert.NotNull(Policy.Block(s with { Example = true }));
    }
}

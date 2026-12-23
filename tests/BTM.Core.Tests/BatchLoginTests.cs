using Xunit;

namespace BTM.Core.Tests;

public sealed class BatchLoginTests
{
    private static readonly LoginItem A = new("player", @"C:\Example\Player.exe", "Test", new string('a', 64));
    private static readonly LoginItem B = A with { Name = "helper", File = @"C:\Other\helper.exe" };
    private sealed class Fake : ILoginStore
    {
        public readonly Dictionary<string, LoginItem> Receipts = [];
        public readonly Dictionary<string, string?> Entries = new() { [A.Name] = A.Command, [B.Name] = B.Command };
        public bool Fail, LoseRelease;
        public Action<LoginItem>? AfterReplace;
        public int Writes;
        public LoginItem? Saved(string name) => Receipts.GetValueOrDefault(name);
        public void Save(LoginItem item) => Receipts.Add(item.Name, item);
        public void Release(LoginItem item) { if (!LoseRelease) Receipts.Remove(item.Name); }
        public void Check(LoginItem item) { if (item != A && item != B) throw new InvalidDataException(); }
        public string? Current(string name) => Entries[name];
        public void Replace(LoginItem item, bool restore)
        {
            Assert.Equal(item, Saved(item.Name));
            Assert.Equal(restore ? null : item.Command, Current(item.Name));
            if (Fail && item == B) throw new IOException();
            Entries[item.Name] = restore ? item.Command : null;
            Writes++;
            AfterReplace?.Invoke(item);
        }
    }
    [Fact]
    public void ExistingCanonicalReceiptFormatSurvivesAndAmbiguousReceiptsFail()
    {
        var old = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(A);
        Assert.Equal(old, LoginReceipt.Encode(A));
        Assert.Equal(A, LoginReceipt.Decode(old));
        string text = System.Text.Encoding.UTF8.GetString(old);
        foreach (string invalid in new[] { text.Insert(1, "\"Name\":\"player\","), text.Insert(1, "\"extra\":0,"),
            text.Replace("\"Command\":", "\"Command\":\"other\",\"Command\":"), text[..text.IndexOf(",\"Command\":", StringComparison.Ordinal)] + "}",
            text[..^2], "{}", "null", "[]", new string(' ', 8193) })
            Assert.Throws<InvalidDataException>(() => LoginReceipt.Decode(System.Text.Encoding.UTF8.GetBytes(invalid)));
    }

    private sealed class Interruptible : ILoginStore
    {
        internal readonly Dictionary<string, byte[]> Receipts = [];
        internal readonly Dictionary<string, string?> Entries = new() { [A.Name] = A.Command, [B.Name] = B.Command };
        internal int Interrupt, Steps;
        private void Step() { if (++Steps == Interrupt) throw new IOException(); }
        public void Check(LoginItem item) { Step(); Assert.True(item == A || item == B); }
        public string? Current(string name) { Step(); return Entries[name]; }
        public LoginItem? Saved(string name) { Step(); return Receipts.TryGetValue(name, out var bytes) ? LoginReceipt.Decode(bytes) : null; }
        public void Save(LoginItem item) { Step(); Receipts.Add(item.Name, LoginReceipt.Encode(item)); Step(); }
        public void Release(LoginItem item) { Step(); Assert.Equal(item.Command, Entries[item.Name]); Receipts.Remove(item.Name); Step(); }
        public void Replace(LoginItem item, bool restore)
        {
            Step(); Assert.Equal(item, LoginReceipt.Decode(Receipts[item.Name]));
            Entries[item.Name] = restore ? item.Command : null; Step();
        }
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EveryInterruptedOperationLeavesAnOriginalOrRecoverableReceipt(bool restoring)
    {
        for (int fail = 1; fail < 256; fail++)
        {
            var store = new Interruptible();
            if (restoring) BatchLogin.Apply(store, [A, B], false);
            store.Steps = 0; store.Interrupt = fail;
            try { BatchLogin.Apply(store, [A, B], restoring); }
            catch (IOException) { }
            bool reachedEnd = store.Steps < fail;
            store.Interrupt = 0;
            foreach (var item in new[] { A, B })
            {
                if (store.Current(item.Name) == null) Assert.Equal(item, store.Saved(item.Name));
                if (store.Saved(item.Name) != null) BatchLogin.Apply(store, [item], true);
                Assert.Equal(item.Command, store.Current(item.Name));
            }
            Assert.Empty(store.Receipts);
            if (reachedEnd) return;
        }
        Assert.Fail("The fault sweep never reached a clean run.");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RestoresEvenAfterAnInterruptedBatch(bool fail)
    {
        var store = new Fake { Fail = fail };
        if (fail) Assert.Throws<IOException>(() => BatchLogin.Apply(store, [A, B], false));
        else BatchLogin.Apply(store, [A, B], false);
        Assert.Equal(2, store.Receipts.Count);
        Assert.Null(store.Current(A.Name));
        store.Fail = false;
        BatchLogin.Apply(store, [B, A], true);
        Assert.Empty(store.Receipts);
        Assert.Equal(A.Command, store.Current(A.Name));
        Assert.Equal(B.Command, store.Current(B.Name));
    }
    [Fact]
    public void PreviewsAllConflictsBeforeTheFirstChange()
    {
        var store = new Fake();
        store.Entries[B.Name] = "external";
        Assert.Throws<InvalidOperationException>(() => BatchLogin.Apply(store, [A, B], false));
        Assert.Empty(store.Receipts);
        Assert.Equal(A.Command, store.Current(A.Name));
        Assert.Throws<InvalidDataException>(() => BatchLogin.Apply(store, [A, A], false));
        Assert.Throws<InvalidOperationException>(() => BatchLogin.Apply(store, [A], true));
    }
    [Fact]
    public void ExternalChangesInvalidateRestoration()
    {
        var store = new Fake();
        BatchLogin.Apply(store, [A], false);
        store.Entries[A.Name] = "external";
        Assert.Throws<InvalidOperationException>(() => BatchLogin.Apply(store, [A], true));
        Assert.Equal(A, store.Saved(A.Name));
        Assert.Equal("external", store.Current(A.Name));
    }
    [Fact]
    public void AReceiptOnlyPreviewCannotRecreateABecameAbsentEntry()
    {
        var store = new Fake();
        BatchLogin.Apply(store, [A, B], false);
        store.Entries[B.Name] = B.Command;
        var plan = BatchLogin.Preview(store, [A, B], true);
        Assert.Equal(1, plan.Writes);
        Assert.Equal(1, plan.ReleaseOnly);
        store.Entries[B.Name] = null;
        Assert.Throws<InvalidOperationException>(plan.Commit);
        Assert.Null(store.Current(A.Name));
        Assert.Null(store.Current(B.Name));
        Assert.Equal(2, store.Writes);
        Assert.Equal(2, store.Receipts.Count);
        Assert.Throws<InvalidOperationException>(plan.Commit);
    }

    [Fact]
    public void ChangedEarlierItemKeepsBothReceiptsForReview()
    {
        var store = new Fake();
        BatchLogin.Apply(store, [A, B], false);
        store.AfterReplace = item => { if (item == B) store.Entries[A.Name] = "changed"; };
        Assert.Throws<InvalidOperationException>(() => BatchLogin.Apply(store, [A, B], true));
        Assert.Equal(2, store.Receipts.Count);
        Assert.Equal("changed", store.Current(A.Name));
        Assert.Equal(B.Command, store.Current(B.Name));
    }

    [Fact]
    public void FrozenSelectionAndLostReceiptDeletionAreChecked()
    {
        var store = new Fake();
        LoginItem[] choices = [A];
        var plan = BatchLogin.Preview(store, choices, false);
        choices[0] = B;
        plan.Commit();
        Assert.Throws<InvalidOperationException>(plan.Commit);
        Assert.Equal(B.Command, store.Current(B.Name));
        Assert.Null(store.Current(A.Name));
        store.LoseRelease = true;
        Assert.Throws<InvalidOperationException>(() => BatchLogin.Apply(store, [A], true));
        Assert.Equal(A, store.Saved(A.Name));
        store.LoseRelease = false;
        var retry = BatchLogin.Preview(store, [A], true);
        Assert.Equal(0, retry.Writes);
        retry.Commit();
        Assert.Equal(2, store.Writes);
        Assert.Empty(store.Receipts);
    }

    [Fact]
    public void RepairsOnlyExactReversions()
    {
        var plan = Policy.Make("example", new("login", "a"), new("enabled", "b"), new("auto", "c"));
        var saved = new Backup(plan, DateTimeOffset.UnixEpoch, Phase.Managed, 3, DateTimeOffset.UnixEpoch);
        Setting Current(Slot slot) => slot == Slot.Login ? plan.Changes[0].Before : plan.Changes[(int)slot].After;
        Assert.Equal([plan.Changes[0]], RestrictionReview.Reverted(plan, saved, Current));
        Assert.Throws<InvalidOperationException>(() => RestrictionReview.Reverted(plan, saved with { Released = 1 }, Current));
        Assert.Throws<InvalidOperationException>(() => RestrictionReview.Reverted(plan, saved, slot => Current(slot) with { Fingerprint = "other" }));
    }
}

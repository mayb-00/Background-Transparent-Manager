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
        public bool Fail;
        public LoginItem? Saved(string name) => Receipts.GetValueOrDefault(name);
        public void Save(LoginItem item) => Receipts.Add(item.Name, item);
        public void Release(LoginItem item) => Receipts.Remove(item.Name);
        public void Check(LoginItem item) { if (item != A && item != B) throw new InvalidDataException(); }
        public string? Current(string name) => Entries[name];
        public void Replace(LoginItem item, bool restore)
        {
            Assert.Equal(item, Saved(item.Name));
            Assert.Equal(restore ? null : item.Command, Current(item.Name));
            if (Fail && item == B) throw new IOException();
            Entries[item.Name] = restore ? item.Command : null;
        }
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

using System.ComponentModel;
using System.Runtime.Versioning;
using BTM.App;
using Xunit;

namespace BTM.Core.Tests;

[SupportedOSPlatform("windows")]
[Trait("Case", "LNK-01")]
public sealed class ShortcutTests
{
    [Fact]
    public void CreatesRealShellLinkBesideOriginalAndRemovesOnlyTheManagedFile()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var folder = new TempLayout();
        var original = Path.Combine(folder.Desktop, "示例.lnk");
        File.WriteAllText(original, "original link must remain unchanged");
        var store = folder.Store();
        Assert.Equal(ShortcutState.Missing, store.Inspect());
        Assert.False(Directory.Exists(folder.State));
        store.Create(); // exercises Windows shell-link save and property readback
        Assert.Equal(ShortcutState.Owned, store.Inspect());
        var link = File.ReadAllBytes(store.LinkPath);
        Assert.Equal(new byte[] { 0x4c, 0, 0, 0 }, link[..4]);
        Assert.Throws<InvalidOperationException>(store.Create);
        Assert.Equal(link, File.ReadAllBytes(store.LinkPath));
        store.Remove();
        Assert.Equal(ShortcutState.Missing, store.Inspect());
        Assert.False(File.Exists(store.LinkPath));
        Assert.Equal("original link must remain unchanged", File.ReadAllText(original));
        store.Create(); // previous receipt can be safely renewed for a missing file
        Assert.Equal(ShortcutState.Owned, store.Inspect());
        Assert.False(link.SequenceEqual(File.ReadAllBytes(store.LinkPath))); // new ownership marker
    }

    [Fact]
    public void SameNameCollisionAndModifiedLinkAreNeverOverwrittenOrRemoved()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var folder = new TempLayout();
        var store = folder.Store();
        File.WriteAllText(store.LinkPath, "external file");
        AssertConflict(store);
        Assert.Equal("external file", File.ReadAllText(store.LinkPath));
        File.Delete(store.LinkPath);
        store.Create();
        File.AppendAllText(store.LinkPath, "changed by user");
        var changed = File.ReadAllBytes(store.LinkPath);
        AssertConflict(store);
        Assert.Equal(changed, File.ReadAllBytes(store.LinkPath));
    }

    [Fact]
    public void MovingBtmAllowsRemovalButRenamingALinkNeverCausesDeletionElsewhere()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var folder = new TempLayout();
        var store = folder.Store();
        store.Create();
        var movedBtm = folder.Store(Path.Combine(folder.Desktop, "Moved", "BTM.exe"));
        Assert.Equal(ShortcutState.StaleTarget, movedBtm.Inspect());
        movedBtm.Remove();
        Assert.Equal(ShortcutState.Missing, store.Inspect());
        store.Create();
        var renamed = Path.Combine(folder.Desktop, "My launch link.lnk");
        File.Move(store.LinkPath, renamed);
        Assert.Equal(ShortcutState.Missing, store.Inspect());
        Assert.Throws<InvalidOperationException>(store.Remove);
        Assert.True(File.Exists(renamed));
    }

    [Fact]
    public void MissingOrCorruptReceiptCannotAuthorizeRemoval()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var folder = new TempLayout();
        var store = folder.Store();
        store.Create();
        var receipt = Assert.Single(Directory.GetFiles(folder.State, "*.json"));
        var link = File.ReadAllBytes(store.LinkPath);
        File.WriteAllText(receipt, "not a valid receipt");
        AssertConflict(store);
        File.Delete(receipt);
        AssertConflict(store);
        Assert.Equal(link, File.ReadAllBytes(store.LinkPath));
    }

    [Fact]
    public void RemoveDoesNotDeleteByPathWhenItCannotPinDeleteAccess()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var folder = new TempLayout();
        var store = folder.Store();
        store.Create();
        using (var reader = new FileStream(store.LinkPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.Equal(ShortcutState.Owned, store.Inspect());
            Assert.Throws<Win32Exception>(store.Remove);
            Assert.True(File.Exists(store.LinkPath));
        }
        store.Remove();
        Assert.False(File.Exists(store.LinkPath));
    }

    private static void AssertConflict(ShortcutStore store)
    {
        Assert.Equal(ShortcutState.Conflict, store.Inspect());
        Assert.Throws<InvalidOperationException>(store.Create);
        Assert.Throws<InvalidOperationException>(store.Remove);
    }

    private sealed class TempLayout : IDisposable
    {
        private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("btm-shortcut-");
        internal string Desktop { get; }
        internal string State => Path.Combine(directory.FullName, "State");
        private readonly string scope = Guid.NewGuid().ToString("N");

        internal TempLayout() => Desktop = directory.CreateSubdirectory("Fake desktop").FullName;
        internal ShortcutStore Store(string? target = null) => new(Desktop, State, "示例（由 BTM 启动）.lnk",
            target ?? Environment.ProcessPath!, "example-player", scope);
        public void Dispose() => directory.Delete(recursive: true);
    }
}

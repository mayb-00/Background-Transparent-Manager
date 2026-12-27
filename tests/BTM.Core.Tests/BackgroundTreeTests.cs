using BTM.Core;
using Xunit;

namespace BTM.Core.Tests;

public class BackgroundTreeTests
{
    private static readonly BackgroundTree Tree = new("hub.exe", "worker.exe", "plugin.exe", "/worker");
    private static readonly DeskPin Root = new(10, 100, Tree.Root, 0, 0, 9);
    private static readonly DeskPin Worker = new(11, 110, Tree.Worker, 0, 0, 10);
    private static readonly DeskPin Plugin = new(12, 120, Tree.Plugin, 0, 0, 11);
    private static readonly OfflineProfile Card = new("paper", "Paper", "Paper", "1", "1", "close", "", "",
        new[] { "entry.exe", Tree.Root, Tree.Worker, Tree.Plugin }.Select(f => new ImageStamp(f, "Example", new string('A', 64))).ToArray(),
        new string('B', 64), new string('C', 64), "1", Tree: Tree);

    [Fact] public void OnlyReturnsUniqueRoot()
    {
        Assert.True(Tree.ValidFor(Card));
        Assert.False((Tree with { Root = "entry.exe" }).ValidFor(Card));
        Assert.False((Tree with { Plugin = Tree.Worker }).ValidFor(Card));
        Assert.Equal(Root, Tree.Select([Plugin, Worker, Root, Worker with { Id = 13, Parent = 11, Created = 115 }]));
        Assert.Equal(Root, Tree.Select([Root]));
        Assert.Null(Tree.Select([Root, Worker, Root with { Id = 13 }]));
        Assert.Null(Tree.Select([Root, Worker with { Parent = 9 }]));
        Assert.Null(Tree.Select([Root, Worker with { Created = 99 }]));
        Assert.Null(Tree.Select([Root, Worker, Plugin with { Parent = 10 }]));
        Assert.Null(Tree.Select([Root, Worker, Plugin with { Window = 44 }]));
        Assert.Null(Tree.Select([Root, Worker, Plugin with { File = "editor.exe" }]));
        Assert.Null(Tree.Select([Root, Worker, Plugin with { Id = 11 }]));
    }
    [Fact] public void SiblingsRequireLiveHistoryAndStrictSubset()
    {
        var tree = Tree with { HomeMarker = "/home", PeerMarker = "/peer" };
        var home = new DeskPin(9, 90, Tree.Worker, 400, 7, 5);
        var peer = Worker with { Parent = 9 };
        DeskPin[] seen = [home, Root, peer, Plugin];
        Assert.True(tree.ValidFor(Card));
        Assert.Null(tree.Select([Root, peer, Plugin]));
        Assert.Equal(Root, tree.SelectPeer(seen, [Root, peer]));
        Assert.Null(tree.SelectPeer(seen, seen));
        Assert.Null(tree.SelectPeer(seen, [Root]));
        Assert.Null(tree.SelectPeer(seen, [Root, peer, Plugin with { Id = 18 }]));
        Assert.Null(tree.SelectPeer(seen, [Root with { Created = 101 }, peer]));
        Assert.Null(tree.SelectPeer([home with { Window = 0 }, Root, peer], [Root, peer]));
        Assert.Null(tree.SelectPeer([home, Root, peer with { Parent = 6 }], [Root, peer]));
        Assert.Null(tree.SelectPeer([home with { Created = 105 }, Root, peer], [Root, peer]));
    }
    [Fact] public void NewMemberInvalidatesApprovalRatherThanExpanding()
    {
        DeskPin[] original = [Root, Worker];
        var grant = new DeskApproval(Card, "test", DeskAction.FinishTreeRoot, original);
        grant.Claim(Card, "test", DeskAction.FinishTreeRoot);
        Assert.Throws<InvalidOperationException>(() => grant.ConsumeTree([Root, Worker, Plugin]));
        Assert.Throws<InvalidOperationException>(() => grant.ConsumeTree(original));
        var next = new DeskApproval(Card, "test", DeskAction.FinishTreeRoot, original);
        next.Claim(Card, "test", DeskAction.FinishTreeRoot);
        Assert.Equal(Root, next.ConsumeTree([Worker, Root]));
        Assert.Throws<InvalidOperationException>(() => next.ConsumeTree(original));
    }
}

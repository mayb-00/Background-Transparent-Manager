namespace BTM.Core;

// A reviewed topology authorizes no action by itself. Never return the descendants as targets.
public sealed record BackgroundTree(string Root, string Worker, string Plugin, string Marker, string? HomeMarker = null, string? PeerMarker = null,
    string? DocumentSwitch = null, string? HomeSwitch = null)
{
    public bool ValidFor(OfflineProfile p)
    {
        var files = new[] { Root, Worker, Plugin };
        static bool Switch(string? value) => value is { Length: > 2 and <= 40 } && value[0] == '/' && value.Skip(1).All(char.IsAsciiLetter);
        return (DocumentSwitch == null && HomeSwitch == null || HomeMarker != null && Switch(DocumentSwitch) &&
                Switch(HomeSwitch) && DocumentSwitch != HomeSwitch) &&
            (HomeMarker == null && PeerMarker == null || Switch(HomeMarker) && Switch(PeerMarker) && PeerMarker != Marker) && p.Residual == "" && !p.TrackLauncher && files.Distinct(StringComparer.OrdinalIgnoreCase).Count() == 3 &&
            files.All(f => p.Images.Skip(1).Any(i => i.File == f && i.Signer == p.Images[0].Signer)) &&
            Switch(Marker);
    }

    public DeskPin? SelectPeer(DeskPin[] original, DeskPin[] current)
    {
        if (PeerMarker == null || HomeMarker == null || original.Length is < 3 or > 32 ||
            original.DistinctBy(p => p.Id).Count() != original.Length || original.Count(p => p.Window != 0) != 1 ||
            current.Length < 2 || current.Any(p => !original.Contains(p))) return null;
        var home = original.Single(p => p.Window != 0);
        if (home.File != Worker || home.WindowThread == 0 || home.Created <= 0 || home.Id <= 0 || home.Parent <= 0 ||
            original.Any(p => p.Id == home.Parent) || original.Count(p => p.File == Root) != 1) return null;
        var cloud = original.Single(p => p.File == Root);
        var peers = original.Where(p => p.File == Worker && p.Parent == home.Id).ToArray();
        if (peers.Length != 1 || cloud.Parent != home.Id || cloud.Created <= home.Created || peers[0].Created <= home.Created ||
            !current.Contains(cloud) || !current.Contains(peers[0])) return null;
        foreach (var item in original.Where(p => p != home && p != cloud && p != peers[0]))
            if (item.Parent != peers[0].Id || item.Created <= peers[0].Created || item.File != Worker && item.File != Plugin) return null;
        if (current.DistinctBy(p => p.Id).Count() != current.Length || current.Any(p => p.Window != 0 || p.Id <= 0 || p.WindowThread != 0)) return null;
        return cloud;
    }

    // In the document layout the editor's helper is NOT a peer to retain or terminate.
    // Both the editor and any direct helper must have exited before the original cloud subtree qualifies.
    public DeskPin? SelectDocument(DeskPin[] original, DeskPin[] current)
    {
        if (DocumentSwitch == null || PeerMarker == null || original.Length is < 3 or > 32 ||
            original.Any(p => p.Id <= 0 || p.Created <= 0 || p.Parent <= 0) ||
            original.DistinctBy(p => p.Id).Count() != original.Length || original.Count(p => p.Window != 0) != 1 ||
            original.Count(p => p.File == Root) != 1) return null;
        var editor = original.Single(p => p.Window != 0);
        var cloud = original.Single(p => p.File == Root);
        if (editor.File != Worker || editor.WindowThread == 0 || original.Any(p => p.Id == editor.Parent) ||
            cloud.Parent != editor.Id || cloud.Created <= editor.Created) return null;
        var helpers = original.Where(p => p.Parent == editor.Id && p != cloud).ToArray();
        if (helpers.Length != 1 || helpers.Any(p => p.File != Worker || p.Created <= editor.Created)) return null;
        var group = original.Where(p => p != editor && !helpers.Contains(p)).ToArray();
        if (group.Length < 2 || Select(group) != cloud || current.Any(p => !group.Contains(p))) return null;
        return Select(current) == cloud ? cloud : null;
    }

    public DeskPin? Select(DeskPin[] pins)
    {
        if (pins.Length is < 1 or > 32 || pins.Any(p => p.Id <= 0 || p.Created <= 0 || p.Window != 0 ||
            p.WindowThread != 0 || p.Parent <= 0 || p.Parent == p.Id) || pins.DistinctBy(p => p.Id).Count() != pins.Length ||
            pins.Count(p => p.File == Root) != 1) return null;
        var root = pins.Single(p => p.File == Root);
        if (pins.Any(p => p.Id == root.Parent)) return null;
        foreach (var item in pins.Where(p => p != root))
        {
            if (item.File != Worker && item.File != Plugin) return null;
            var parent = pins.SingleOrDefault(p => p.Id == item.Parent);
            if (parent == null || parent.Created >= item.Created) return null;
            if (parent == root)
            {
                if (item.File != Worker) return null;
            }
            else if (parent.File != Worker || parent.Parent != root.Id) return null;
        }
        return root;
    }
}

namespace BTM.Core;

public enum SketchRole { Container, Button, MenuItem, Other, Boundary }
public sealed record SketchNode(int Parent, SketchRole Role);
public sealed record SurfaceSketch(SketchNode[] Nodes, bool Limited)
{
    public const int Limit = 16;

    // Raw children of the window and one additional level of known containers.
    public static SurfaceSketch Read<T>(T root, Func<T, T?> first, Func<T, T?> next,
        Func<T, SketchRole> classify, CancellationToken stop) where T : class
    {
        var parents = new Queue<(T Element, int Index)>();
        parents.Enqueue((root, -1));
        var nodes = new List<SketchNode>();
        bool limited = false;
        while (parents.TryDequeue(out var parent))
        {
            stop.ThrowIfCancellationRequested();
            var child = first(parent.Element);
            stop.ThrowIfCancellationRequested();
            while (child != null)
            {
                stop.ThrowIfCancellationRequested();
                var role = classify(child);
                stop.ThrowIfCancellationRequested();
                if (!Enum.IsDefined(role)) throw new InvalidDataException();
                if (role == SketchRole.Container && parent.Index == -1) parents.Enqueue((child, nodes.Count));
                else if (role is not (SketchRole.Button or SketchRole.MenuItem)) limited = true;
                nodes.Add(new(parent.Index, role));
                if (nodes.Count == Limit) return new([.. nodes], true);
                stop.ThrowIfCancellationRequested();
                child = next(child);
                stop.ThrowIfCancellationRequested();
            }
        }
        return new([.. nodes], limited);
    }

    public static SketchReport Compare(SurfaceSketch a, SurfaceSketch b)
    {
        if (a.Limited != b.Limited || !a.Nodes.SequenceEqual(b.Nodes)) return new("changed", "retry-later");
        int commands = a.Nodes.Count(n => n.Role is SketchRole.Button or SketchRole.MenuItem);
        return new(a.Limited ? "partial" : "sampled", commands > 0 ? "review-controls" : "review-alternative",
            a.Nodes.Length, commands);
    }
}

public sealed record SketchReport(string State, string Next, int? Items = null, int? Commands = null)
{
    public bool ActionAuthorized => false;
}

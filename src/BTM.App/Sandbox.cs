using BTM.Core;

namespace BTM.App;

// Deliberately separate from the registry journal and Windows adapter. Discarded on close.
internal sealed class Sandbox : ISettings, IJournal
{
    private readonly Setting[] values = [new("absent", "sample"), new("enabled", "sample"), new("auto", "sample")];
    private Backup? saved;
    public string Identity() => "example";
    public Setting Read(Slot slot) => values[(int)slot];
    public void Replace(Slot slot, Setting before, Setting after)
    {
        if (Read(slot) != before) throw new InvalidOperationException();
        values[(int)slot] = after;
    }
    public Backup? Load() => saved;
    public void Save(Backup b) => saved = b;
    public bool Managed => saved?.Phase == Phase.Managed;
    public Plan Preview() => Policy.Make(Identity(), values[0], values[1], values[2]);
    public void Toggle()
    {
        var tx = new Transaction(this, this);
        if (Managed) tx.Restore(); else tx.Apply(Preview());
    }
    public AppSnapshot Render(AppSnapshot sample)
    {
        if (!sample.Example) throw new InvalidOperationException();
        if (values[1].Value == "disabled") sample.Entries[1] = sample.Entries[1] with { Status = Startup.Disabled, Details = "已禁用，任务定义保留" };
        if (values[2].Value == "manual") sample.Entries[2] = sample.Entries[2] with { Status = Startup.Manual, Details = "手动启动 · 现有服务仍在运行" };
        return sample;
    }
}

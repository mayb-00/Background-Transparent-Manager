namespace BTM.App;

// Revocation only. Enabling a preference requires the corresponding live prompt.
internal static class PreferenceMenu
{
    internal static void AddTo(ContextMenuStrip menu, Form owner, string id, bool supportsPreserved, Action? changed = null)
    {
        var items = new List<(ToolStripMenuItem Item, PreferenceKind Kind, string Title)>();
        void Add(PreferenceKind kind, string title)
        {
            var item = new ToolStripMenuItem(title);
            item.Click += (_, _) =>
            {
                LaunchFlow.ResetPreference(owner, id, kind);
                if (!owner.IsDisposed) changed?.Invoke();
            };
            items.Add((item, kind, title));
            menu.Items.Add(item);
        }
        Add(PreferenceKind.Quiet, "关闭安静模式");
        Add(PreferenceKind.Ordinary, "恢复普通启动询问");
        if (supportsPreserved) Add(PreferenceKind.Preserved, "恢复保留并启动询问");
        Add(PreferenceKind.Keep, "恢复退出询问（取消自动保留）");
        Add(PreferenceKind.Selection, "清除退出时的组件预选");
        menu.Opening += (_, _) =>
        {
            foreach (var (item, kind, title) in items)
            {
                var saved = new LaunchPreferenceStore(id, kind).HasRecord();
                item.Enabled = saved != false;
                item.Text = title + (saved switch { false => "  ·  未记忆", null => "  ·  无法读取", _ => "" });
            }
        };
    }
}

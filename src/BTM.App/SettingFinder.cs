using BTM.Core;

namespace BTM.App;

internal sealed class SettingFinder : Form
{
    internal LumenFact? Selected { get; private set; }

    internal SettingFinder(LumenLibrary library)
    {
        Text = "跨软件找设置";
        Font = new Font("Microsoft YaHei UI", 10);
        AutoScaleMode = AutoScaleMode.Font;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(640, 480);
        MinimumSize = new Size(460, 380);
        ShowInTaskbar = MinimizeBox = false;
        Padding = new Padding(16);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 6 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        for (int i = 0; i < 6; i++)
            layout.RowStyles.Add(i is 3 or 4 ? new RowStyle(SizeType.Percent, i == 3 ? 55 : 45)
                : new RowStyle(SizeType.AutoSize));
        void Wide(Control control, int row)
        {
            layout.Controls.Add(control, 0, row);
            layout.SetColumnSpan(control, 2);
        }
        Wide(new Label { AutoSize = true, Text = "仅查本地历史资料，未核对当前安装或设置值。" }, 0);
        var query = new TextBox { PlaceholderText = "输入设置关键词或软件名", AccessibleName = "设置关键词或软件名",
            Dock = DockStyle.Fill, MaxLength = 80, TabIndex = 0 };
        var category = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "设置分类",
            Width = 130, TabIndex = 1 };
        category.Items.AddRange(["全部设置", "开机启动", "其他设置"]);
        category.SelectedIndex = 0;
        layout.Controls.Add(query, 0, 1);
        layout.Controls.Add(category, 1, 1);
        var count = new Label { AutoSize = true };
        Wide(count, 2);
        var list = new ListBox { Dock = DockStyle.Fill, HorizontalScrollbar = true, IntegralHeight = false,
            AccessibleName = "匹配的设置资料", TabIndex = 2 };
        Wide(list, 3);
        var preview = new TextBox { ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical,
            Dock = DockStyle.Fill, AccessibleName = "所选资料与适用限制", TabIndex = 3 };
        Wide(preview, 4);
        var use = new Button { Text = "查看软件资料", AutoSize = true, Anchor = AnchorStyles.Left, TabIndex = 4 };
        var back = new Button { Text = "取消", AutoSize = true, DialogResult = DialogResult.Cancel,
            Anchor = AnchorStyles.Right, TabIndex = 5 };
        layout.Controls.Add(use, 0, 5);
        layout.Controls.Add(back, 1, 5);
        Controls.Add(layout);
        AcceptButton = use;
        CancelButton = back;
        LumenFact[] rows = [];
        LumenFact? Current() => (uint)list.SelectedIndex < (uint)rows.Length ? rows[list.SelectedIndex] : null;
        void ShowSelection()
        {
            var item = Current();
            use.Enabled = item != null;
            use.Text = item?.Pin is null ? "查看软件资料" : "查看并核对版本";
            preview.Text = item == null ? "" : item.Name + " · " + LumenDialog.Explain(item) +
                (item.Pin is null ? "" : "\r\n按 Enter 只读核对安装文件，不读取设置值。");
        }
        void Filter()
        {
            LumenTopic? topic = category.SelectedIndex switch { 1 => LumenTopic.Startup, 2 => LumenTopic.Settings, _ => null };
            list.BeginUpdate();
            try
            {
                list.Items.Clear();
                rows = library.SearchSettings(query.Text.Trim(), topic);
                foreach (var item in rows)
                {
                    var group = item.Topic == LumenTopic.Startup ? "开机启动" : "设置";
                    list.Items.Add($"{item.Name} · {item.Version} · {group}    {item.Finding}");
                }
                if (rows.Length > 0) list.SelectedIndex = 0;
                count.Text = rows.Length == 0 ? "没有匹配资料，不能据此判断没有此设置。" : $"找到 {rows.Length} 条资料";
                ShowSelection();
            }
            finally { list.EndUpdate(); }
        }
        use.Click += (_, _) =>
        {
            if (Current() is not { } item) return;
            Selected = item;
            DialogResult = DialogResult.OK;
        };
        list.SelectedIndexChanged += (_, _) => ShowSelection();
        query.TextChanged += (_, _) => Filter();
        category.SelectedIndexChanged += (_, _) => Filter();
        Shown += (_, _) => query.Focus();
        Filter();
    }
}

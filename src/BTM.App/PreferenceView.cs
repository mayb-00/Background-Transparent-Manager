namespace BTM.App;

internal sealed class PreferenceView : Form
{
    internal readonly ComboBox Apps = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    internal readonly Button RefreshValue = new() { Text = "刷新当前设置" };
    internal readonly Button SaveValue = new() { Text = "预览并保存" };
    internal readonly Button RestoreValue = new() { Text = "恢复原设置" };
    internal readonly Button Trial = new() { Text = "预览可恢复实验" };
    internal readonly Button VerifyEffect = new() { Text = "验证关闭效果" };
    internal readonly Button CancelTrial = new() { Text = "撤销实验" };
    internal readonly TextBox Details = new()
    {
        Multiline = true,
        ReadOnly = true,
        ScrollBars = ScrollBars.Vertical,
        AccessibleName = "当前设置与操作详情"
    };

    internal PreferenceView()
    {
        SuspendLayout();
        Text = "统一关闭行为管理";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        Font = new Font("Microsoft YaHei UI", 10);
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(580, 430);
        AutoScroll = true;

        Apps.Items.AddRange(new object[] { "雷电 14.1.1.0 默认实例", "抖音 8.8.1" });
        Apps.SelectedIndex = 0;
        AddLabel("应用", 19);
        Apps.SetBounds(76, 16, 294, 30);
        Controls.Add(Apps);
        AddButton(RefreshValue, 382, 12);

        AddLabel("保存会更改应用的关闭设置。请先预览，确认后再保存。", 62);
        AddButton(SaveValue, 16, 90);
        AddButton(RestoreValue, 199, 90);

        AddLabel("可恢复实验用于临时试用。先预览实验，再验证关闭效果；可撤销实验。", 144);
        AddButton(Trial, 16, 172);
        AddButton(VerifyEffect, 199, 172);
        AddButton(CancelTrial, 382, 172);

        AddLabel(Details.AccessibleName, 226);
        Details.SetBounds(16, 254, 536, 158);
        Controls.Add(Details);
        ResumeLayout(true);
    }

    private void AddLabel(string text, int top) => Controls.Add(new Label
    {
        Text = text, AutoSize = true, Location = new Point(16, top)
    });

    private void AddButton(Button button, int left, int top)
    {
        button.SetBounds(left, top, 170, 36);
        Controls.Add(button);
    }
}

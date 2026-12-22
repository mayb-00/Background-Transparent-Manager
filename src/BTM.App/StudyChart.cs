using BTM.Core;

namespace BTM.App;

// Every column is one sample, not an interpolated interval. Missing data stays a gap.
internal sealed class StudyChart : Control
{
    private UsageSample[] points = [];
    private readonly ToolTip tip = new();
    private int hover = -1;
    internal StudyChart()
    {
        DoubleBuffered = true;
        BackColor = Color.FromArgb(250, 249, 243);
        Dock = DockStyle.Top;
        AccessibleName = "私有内存抽样列图，深色为后台角色，黄色为未知";
        MouseLeave += (_, _) => { hover = -1; tip.Hide(this); };
    }
    internal void Set(StudySeries? series)
    {
        points = series?.Samples.ToArray() ?? [];
        hover = -1;
        Visible = points.Length > 0;
        Invalidate();
    }
    private int Gap => LogicalToDeviceUnits(12);
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (points.Length == 0 || e.X < Gap || e.X >= Width - Gap) return;
        int index = (e.X - Gap) * points.Length / Math.Max(1, Width - Gap * 2);
        if (index == hover) return;
        hover = index;
        var p = points[index];
        string usage = p.Bytes.HasValue ? $"全部 {p.Bytes.Value / 1048576d:F1} MiB · 后台 {p.Background / 1048576d:F1} MiB" : "样本不完整";
        tip.Show($"{p.At.LocalDateTime:HH:mm:ss}  {usage}", this, e.X, 0, 2500);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (points.Length == 0) return;
        int w = Width - Gap * 2, bottom = Height - Gap, h = bottom - Gap * 2 - Font.Height;
        if (h < 1 || w < 1) return;
        var high = Math.Max(1, points.Max(p => p.Bytes) ?? 0);
        string peak = points.All(x => x.Bytes == null) ? "没有完整样本" : $"峰值 {high / 1048576d:F1} MiB · 深色为后台";
        TextRenderer.DrawText(e.Graphics, peak, Font,
            new Rectangle(Gap, Gap, w, Font.Height + 3), Color.FromArgb(35, 63, 73), TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        using var fill = new SolidBrush(Color.FromArgb(165, 193, 177));
        using var bg = new SolidBrush(Color.FromArgb(35, 95, 84));
        using var missing = new SolidBrush(Color.FromArgb(214, 134, 37));
        e.Graphics.DrawLine(Pens.Gainsboro, Gap, bottom, Gap + w, bottom);
        for (int i = 0; i < points.Length; i++)
        {
            var p = points[i];
            int x = Gap + w * i / points.Length;
            int width = Math.Max(1, Gap + w * (i + 1) / points.Length - x - 2);
            if (p.Bytes == null) { e.Graphics.FillRectangle(missing, x, bottom - 3, width, 3); continue; }
            int total = (int)Math.Round(h * (double)p.Bytes.Value / high);
            int part = (int)Math.Round(h * (double)(p.Background ?? 0) / high);
            e.Graphics.FillRectangle(fill, x, bottom - total, width, total);
            e.Graphics.FillRectangle(bg, x, bottom - part, width, part);
        }
    }
    protected override void Dispose(bool disposing) { if (disposing) tip.Dispose(); base.Dispose(disposing); }
}

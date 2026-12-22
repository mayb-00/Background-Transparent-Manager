using BTM.Core;
using System.Drawing.Drawing2D;

namespace BTM.App;

// The engraving is an index, not a fabricated activity curve. Counts and their
// accessible text come from RolePlate and remain available without the image.
internal static class HomeArt
{
    internal static Bitmap Load(string name)
    {
        using var stream = typeof(HomeArt).Assembly.GetManifestResourceStream($"BTM.{name}.png")
            ?? throw new InvalidDataException("缺少内置图版。");
        using var source = new Bitmap(stream);
        return new Bitmap(source);
    }
}

// Six transparent plates, in printing order. Fade an unoccupied layer, never
// remove the reference geometry. Mixed/unknown roles are printed neutrally.
internal sealed class Engraving(Bitmap print, RolePlate data) : Control
{
    protected override void OnPaint(PaintEventArgs e)
    {
        int h = print.Height / 6;
        var g = e.Graphics;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        using var tint = new System.Drawing.Imaging.ImageAttributes();
        for (int layer = 0; layer < 6; layer++)
        {
            int? count = layer switch { 1 => data.Background, 2 => data.Tray, 4 => data.Main, _ => 1 };
            float opacity = count switch { null => .48f, 0 => .24f, _ => 1f };
            tint.SetColorMatrix(new System.Drawing.Imaging.ColorMatrix { Matrix33 = opacity });
            g.DrawImage(print, ClientRectangle, 0, h * layer, print.Width, h, GraphicsUnit.Pixel, tint);
        }
    }
}

internal sealed class RoleMark(RuntimeState state) : Control
{
    protected override void OnPaint(PaintEventArgs e)
    {
        int diameter = Math.Min(Height, Width) - 2;
        if (diameter < 4) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new Rectangle(1, 1, diameter, diameter);
        using var pen = new Pen(ForeColor, Math.Max(1, DeviceDpi / 96f));
        if (state == RuntimeState.Uncertain) pen.DashStyle = DashStyle.Dot;
        g.DrawEllipse(pen, rect);
        if (state is RuntimeState.Absent or RuntimeState.Uncertain) return;
        using var outline = new GraphicsPath();
        outline.AddEllipse(rect);
        var save = g.Save();
        g.SetClip(outline, CombineMode.Intersect);
        int step = LogicalToDeviceUnits(state == RuntimeState.Background ? 6 : 4);
        for (int x = -diameter; x < diameter; x += Math.Max(2, step))
            g.DrawLine(pen, x, diameter, x + diameter * .7f, 0);
        g.Restore(save);
    }
}

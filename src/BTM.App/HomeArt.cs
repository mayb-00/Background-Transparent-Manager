using System.Drawing.Drawing2D;

namespace BTM.App;

// Vector artwork in device-independent coordinates. No assets or network requests.
internal sealed class HomeArt : Panel
{
    internal HomeArt() { DoubleBuffered = ResizeRedraw = true; }
    protected override void OnPaint(PaintEventArgs e)
    {
        if (Width < 1 || Height < 1) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float scale = Height / 156f, w = Width / scale;
        g.ScaleTransform(scale, scale);
        using var outline = ShellTile.Shape(w, 156, 18);
        g.SetClip(outline);
        using var sky = new LinearGradientBrush(new PointF(0, 0), new PointF(w, 10), Color.FromArgb(15, 51, 65), Color.FromArgb(107, 184, 178));
        g.FillPath(sky, outline);
        float x = w * .81f;
        for (int i = 3; i >= 0; --i)
        {
            float r = 24 + i * 15;
            using var light = new SolidBrush(Color.FromArgb(i == 0 ? 255 : 23, 255, 237, 192));
            g.FillEllipse(light, x - r, 56 - r, r * 2, r * 2);
        }
        void Ridge(Color color, params PointF[] points)
        {
            using var path = new GraphicsPath();
            path.AddCurve(points, .32f);
            path.AddLine(w + 4, 158, -4, 158);
            path.CloseFigure();
            using var fill = new SolidBrush(color);
            g.FillPath(fill, path);
        }
        Ridge(Color.FromArgb(90, 163, 162), new(-4, 125), new(w * .52f, 91), new(w * .66f, 48), new(w * .79f, 94), new(w * .93f, 63), new(w + 4, 69));
        Ridge(Color.FromArgb(53, 130, 137), new(-4, 138), new(w * .48f, 109), new(w * .64f, 79), new(w * .77f, 108), new(w * .91f, 85), new(w + 4, 56));
        Ridge(Color.FromArgb(29, 99, 109), new(-4, 158), new(w * .49f, 138), new(w * .59f, 103), new(w * .78f, 129), new(w * .91f, 98), new(w + 4, 82));
        var pine = Color.FromArgb(19, 72, 83);
        Ridge(pine, new(-4, 159), new(w * .53f, 129), new(w * .76f, 147), new(w * .91f, 124), new(w + 4, 100));
        using var forest = new SolidBrush(pine);
        for (int i = 0; i < 29; ++i)
        {
            float xx = w - i * 4, y = 106 + i * 1.36f, h = 9 + i * 17 % 15;
            g.FillPolygon(forest, new PointF[] { new(xx - 5, y + 3), new(xx, y - h), new(xx + 5, y + 3) });
        }
        using var shade = new LinearGradientBrush(new PointF(0, 0), new PointF(w * .71f, 0), Color.FromArgb(15, 51, 65), Color.FromArgb(0, 15, 51, 65));
        shade.WrapMode = WrapMode.TileFlipX;
        shade.InterpolationColors = new ColorBlend { Positions = [0, .56f, 1], Colors = [Color.FromArgb(15, 51, 65), Color.FromArgb(240, 15, 51, 65), Color.FromArgb(0, 15, 51, 65)] };
        g.FillRectangle(shade, 0, 0, w * .71f, 156);
    }
}

internal class ShellTile : Panel
{
    internal Color Fill = Color.White;
    internal ShellTile() { DoubleBuffered = ResizeRedraw = true; }
    internal static GraphicsPath Shape(float w, float h, float r)
    {
        var path = new GraphicsPath();
        var d = Math.Min(Math.Min(w, h), 2 * r);
        path.AddArc(0, 0, d, d, 180, 90); path.AddArc(w - d, 0, d, d, 270, 90);
        path.AddArc(w - d, h - d, d, d, 0, 90); path.AddArc(0, h - d, d, d, 90, 90);
        path.CloseFigure(); return path;
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        if (Width < 3 || Height < 3) return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = Shape(Width - 1, Height - 1, LogicalToDeviceUnits(13));
        using var brush = new SolidBrush(Fill);
        e.Graphics.FillPath(brush, path);
    }
}

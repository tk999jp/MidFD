using System.Drawing.Drawing2D;

namespace MidFD.StandaloneVisuals;

internal static class SoftRoundedBarRenderer
{
    internal static void Draw(Graphics graphics, RectangleF bounds, Color color, bool verticalGradient, int dpi = 96)
    {
        ArgumentNullException.ThrowIfNull(graphics);
        if (bounds.Width <= 0f || bounds.Height <= 0f) return;

        float strokeWidth = Math.Max(0.6f, Math.Max(1, dpi) / 160f);
        float radius = Math.Min(Math.Min(bounds.Width, bounds.Height) / 2f, 4f * Math.Max(1, dpi) / 96f);
        Color highlight = Mix(color, Color.White, 0.22f);
        Color shade = Mix(color, Color.FromArgb(19, 25, 32), 0.13f);
        using var brush = new LinearGradientBrush(bounds, highlight, shade,
            verticalGradient ? LinearGradientMode.Vertical : LinearGradientMode.Horizontal);

        if (radius < 1f || bounds.Width < 2f || bounds.Height < 2f)
        {
            graphics.FillRectangle(brush, bounds);
            return;
        }

        using GraphicsPath path = CreateRoundedRectangle(bounds, radius);
        graphics.FillPath(brush, path);
        Color edge = Mix(color, Color.White, 0.18f);
        using var outline = new Pen(Color.FromArgb(Math.Min((int)color.A, 112), edge), strokeWidth);
        graphics.DrawPath(outline, path);
    }

    internal static GraphicsPath CreateRoundedRectangle(RectangleF bounds, float radius)
    {
        var path = new GraphicsPath();
        if (bounds.Width <= 0f || bounds.Height <= 0f)
        {
            path.AddRectangle(bounds);
            return path;
        }

        float diameter = Math.Min(Math.Min(bounds.Width, bounds.Height), Math.Max(0f, radius * 2f));
        if (diameter < 1f)
        {
            path.AddRectangle(bounds);
            return path;
        }

        float right = bounds.Right - diameter;
        float bottom = bounds.Bottom - diameter;
        path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180f, 90f);
        path.AddArc(right, bounds.Top, diameter, diameter, 270f, 90f);
        path.AddArc(right, bottom, diameter, diameter, 0f, 90f);
        path.AddArc(bounds.Left, bottom, diameter, diameter, 90f, 90f);
        path.CloseFigure();
        return path;
    }

    private static Color Mix(Color source, Color target, float amount)
    {
        float blend = Math.Clamp(amount, 0f, 1f);
        return Color.FromArgb(source.A,
            (int)Math.Round(source.R + ((target.R - source.R) * blend)),
            (int)Math.Round(source.G + ((target.G - source.G) * blend)),
            (int)Math.Round(source.B + ((target.B - source.B) * blend)));
    }
}

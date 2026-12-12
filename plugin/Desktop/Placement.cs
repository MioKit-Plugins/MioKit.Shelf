using Avalonia;
using Vanara.PInvoke;

namespace MioKit.Shelf.Desktop;

internal static class Placement
{
    public static PixelPoint Cursor() => OperatingSystem.IsWindows() && User32.GetCursorPos(out var point)
        ? new PixelPoint(point.X, point.Y) : default;

    public static PixelPoint Edge(PixelRect area, PixelSize size, bool left, double ratio)
    {
        var dy = Math.Max(0, area.Height - size.Height);
        return new(left ? area.X : Math.Max(area.X, area.Right - size.Width),
            area.Y + (int)Math.Round(Math.Clamp(ratio, 0, 1) * dy));
    }

    public static PixelPoint Beside(PixelRect area, PixelSize size, PixelPoint anchor, int gap)
    {
        var x = anchor.X + gap;
        if (x + size.Width > area.Right) x = anchor.X - gap - size.Width;
        return new(Math.Clamp(x, area.X, Math.Max(area.X, area.Right - size.Width)),
            Math.Clamp(anchor.Y - size.Height / 4, area.Y, Math.Max(area.Y, area.Bottom - size.Height)));
    }
}

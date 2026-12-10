using System.Windows;
using System.Windows.Media;

using DiskDoctor.App.Effects;

namespace DiskDoctor.App.Charts;

/// <summary>
/// App backdrop (ui-design.md v2): drifting colour glows over a dotted floor seen in perspective that
/// moves towards the viewer, in two parallax layers. Purely decorative: not hit-testable, off in high contrast.
/// </summary>
public sealed class AuroraBackground : AnimatedElement
{
    private static readonly Color Base = Color.FromRgb(0x07, 0x08, 0x0C);
    private static readonly (double X, double Y, double W, double H, Color C, double Phase)[] Glows =
    [
        (0.22, 0.05, 680, 460, Color.FromArgb(0x70, 0x7C, 0x5C, 0xFF), 0),
        (0.62, 0.22, 760, 420, Color.FromArgb(0x52, 0x00, 0xC2, 0xA8), 2.1),
        (0.92, 0.95, 700, 520, Color.FromArgb(0x47, 0xFF, 0x6A, 0x2B), 4.2),
    ];

    public AuroraBackground() => IsHitTestVisible = false;

    protected override void OnRender(DrawingContext drawingContext)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        drawingContext.DrawRectangle(new SolidColorBrush(Base), null, new Rect(0, 0, w, h));
        if (!Motion.Decorations || w <= 0 || h <= 0)
        {
            return;
        }

        var t = Time;
        foreach (var g in Glows)
        {
            var drift = Math.Sin((t / 4.5) + g.Phase);
            var scale = 1 + (0.08 * drift);
            var brush = new RadialGradientBrush(g.C, Color.FromArgb(0, g.C.R, g.C.G, g.C.B));
            var center = new Point((g.X * w) + (drift * 24), (g.Y * h) - (drift * 18));
            drawingContext.DrawEllipse(brush, null, center, g.W / 2 * scale, g.H / 2 * scale);
        }

        DrawFloor(drawingContext, w, h, t, spacing: 1.0, speed: 0.55, from: Color.FromRgb(0x5E, 0xEA, 0xD4), to: Color.FromRgb(0x6F, 0x8B, 0xFF), maxAlpha: 0.75, size: 1.3);
        DrawFloor(drawingContext, w, h, t, spacing: 2.0, speed: 0.3, from: Color.FromRgb(0xB1, 0x5C, 0xFF), to: Color.FromRgb(0xFF, 0x7A, 0xC8), maxAlpha: 0.55, size: 1.7);
    }

    private static void DrawFloor(DrawingContext dc, double w, double h, double t, double spacing, double speed, Color from, Color to, double maxAlpha, double size)
    {
        var horizon = h * 0.42;
        var focal = (h - horizon) * 0.85;
        var far = 22.0;
        var phase = (t * speed) % spacing;
        for (var z = spacing - phase; z < far; z += spacing)
        {
            if (z < 0.6)
            {
                continue;
            }

            var y = horizon + (focal / z);
            if (y > h + 4)
            {
                continue;
            }

            var depth = 1 - (z / far);
            var alpha = maxAlpha * depth * depth;
            var r = Math.Max(0.5, size * 3.2 / z);
            for (var x = -14.0; x <= 14.0; x += spacing)
            {
                var sx = (w / 2) + (x * focal / z * 0.9);
                if (sx < -4 || sx > w + 4)
                {
                    continue;
                }

                var u = (x + 14) / 28;
                var c = Color.FromArgb(
                    (byte)(alpha * 255),
                    (byte)(from.R + ((to.R - from.R) * u)),
                    (byte)(from.G + ((to.G - from.G) * u)),
                    (byte)(from.B + ((to.B - from.B) * u)));
                dc.DrawEllipse(new SolidColorBrush(c), null, new Point(sx, y), r, r);
            }
        }
    }
}

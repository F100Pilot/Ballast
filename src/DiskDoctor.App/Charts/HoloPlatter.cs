using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

using DiskDoctor.App.Effects;
using DiskDoctor.Domain.Visualization;

namespace DiskDoctor.App.Charts;

/// <summary>
/// Holographic platter (US-10.1, ui-design.md v2): the drive composition as a slowly rotating 3D ring, with
/// visible walls, a specular sweep, glowing orbit rings, particles and floating labels that overlap it.
/// Geometry comes from <see cref="HoloGeometry"/>; values are also in the legend and tooltips.
/// </summary>
public sealed class HoloPlatter : AnimatedElement
{
    public static readonly DependencyProperty SegmentsProperty = DependencyProperty.Register(
        nameof(Segments), typeof(IReadOnlyList<ChartSegment>), typeof(HoloPlatter),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CenterTextProperty = DependencyProperty.Register(
        nameof(CenterText), typeof(string), typeof(HoloPlatter), new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CenterSubTextProperty = DependencyProperty.Register(
        nameof(CenterSubText), typeof(string), typeof(HoloPlatter), new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.AffectsRender));

    private const double Tilt = 0.42;
    private const double Thickness = 20;
    private static readonly Color Teal = Color.FromRgb(0x5E, 0xEA, 0xD4);
    private static readonly Color Violet = Color.FromRgb(0xB1, 0x5C, 0xFF);

    public HoloPlatter() => ToolTipService.SetInitialShowDelay(this, 0);

    public IReadOnlyList<ChartSegment>? Segments
    {
        get => (IReadOnlyList<ChartSegment>?)GetValue(SegmentsProperty);
        set => SetValue(SegmentsProperty, value);
    }

    public string CenterText
    {
        get => (string)GetValue(CenterTextProperty);
        set => SetValue(CenterTextProperty, value);
    }

    public string CenterSubText
    {
        get => (string)GetValue(CenterSubTextProperty);
        set => SetValue(CenterSubTextProperty, value);
    }

    private double Rotation => Time * 0.12;

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 420 : availableSize.Width, double.IsInfinity(availableSize.Height) ? 340 : availableSize.Height);

    protected override void OnRender(DrawingContext drawingContext)
    {
        var dc = drawingContext;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        var segments = Segments;
        if (segments is null || segments.Count == 0 || ActualWidth <= 0)
        {
            return;
        }

        var (view, outer, inner) = Layout();
        var t = Time;
        var sweeps = HoloGeometry.Sweeps(segments.Select(s => s.Value).ToList(), Rotation);

        // Light beam under the platter.
        var beam = new RadialGradientBrush(Color.FromArgb(0x66, Teal.R, Teal.G, Teal.B), Color.FromArgb(0, Teal.R, Teal.G, Teal.B));
        dc.DrawEllipse(beam, null, P(view.Project(0, 0, -Thickness)), outer * 1.2, outer * Tilt * 1.5);

        // Base disc with a soft violet rim glow.
        var rim = new Pen(new SolidColorBrush(Color.FromArgb(0x80, Violet.R, Violet.G, Violet.B)), 2);
        dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(0xE6, 0x0C, 0x0F, 0x15)), rim, Ellipse(view, outer * 1.04, 0));

        // Inner walls (back half, seen through the hole), outer walls (front half), then the top faces.
        for (var i = 0; i < segments.Count; i++)
        {
            var (s, e) = sweeps[i];
            if (HoloGeometry.Wall(view, inner, s, e, 0, Thickness, outerWall: false) is { } back)
            {
                dc.DrawGeometry(Shade(segments[i].Brush, 0.35), null, Polygon(back));
            }
        }

        for (var i = 0; i < segments.Count; i++)
        {
            var (s, e) = sweeps[i];
            if (HoloGeometry.Wall(view, outer, s, e, 0, Thickness, outerWall: true) is { } front)
            {
                dc.DrawGeometry(Shade(segments[i].Brush, 0.55), null, Polygon(front));
            }
        }

        var gap = new Pen(new SolidColorBrush(Color.FromRgb(0x07, 0x08, 0x0C)), 1.5);
        for (var i = 0; i < segments.Count; i++)
        {
            var (s, e) = sweeps[i];
            if (e - s > 0)
            {
                dc.DrawGeometry(segments[i].Brush, gap, Polygon(HoloGeometry.RingFace(view, outer, inner, s, e, Thickness)));
            }
        }

        // Specular sweep across the top face.
        var spec = (t * 0.6) % HoloGeometry.FullTurn;
        dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)), null, Polygon(HoloGeometry.RingFace(view, outer, inner, spec, spec + 0.35, Thickness + 0.5)));

        // Hub.
        var hub = new RadialGradientBrush(Color.FromRgb(0x1B, 0x20, 0x30), Color.FromRgb(0x0B, 0x0D, 0x12));
        dc.DrawGeometry(hub, new Pen(new SolidColorBrush(Color.FromArgb(0x99, Teal.R, Teal.G, Teal.B)), 1.5), Ellipse(view, inner * 0.9, Thickness));

        // Floating glow rings, rotating in opposite directions (dash offset), and orbiting particles.
        DrawGlowRing(dc, view, outer * 1.12, Thickness + 46, Teal, t * 14);
        DrawGlowRing(dc, view, outer * 0.82, Thickness + 84, Violet, -t * 20);
        for (var k = 0; k < 10; k++)
        {
            var a = (k / 10.0 * HoloGeometry.FullTurn) + (t * 0.35);
            var p = P(view.Project(outer * 1.12, a, Thickness + 46));
            var c = (k % 3) switch { 0 => Teal, 1 => Violet, _ => Color.FromRgb(0xFF, 0x8A, 0x4C) };
            var halo = new RadialGradientBrush(Color.FromArgb(0xCC, c.R, c.G, c.B), Color.FromArgb(0, c.R, c.G, c.B));
            dc.DrawEllipse(halo, null, p, 7, 7);
            dc.DrawEllipse(new SolidColorBrush(c), null, p, k % 3 == 0 ? 2.6 : 1.8, k % 3 == 0 ? 2.6 : 1.8);
        }

        // Centre figure floats above the hub, in front of the platter.
        var hubTop = view.Project(0, 0, Thickness + 34);
        var big = ChartText.Create(this, CenterText, 34, Brushes.White, semibold: true, family: "Segoe UI Variable Display, Segoe UI");
        var small = ChartText.Create(this, CenterSubText.ToUpperInvariant(), 11, new SolidColorBrush(Color.FromRgb(0xA3, 0xAB, 0xBC)));
        dc.DrawText(big, new Point(hubTop.X - (big.Width / 2), hubTop.Y - big.Height));
        dc.DrawText(small, new Point(hubTop.X - (small.Width / 2), hubTop.Y + 2));

        // Floating labels for the four largest groups, bobbing, overlapping the platter edge.
        var labelled = Enumerable.Range(0, segments.Count)
            .Where(i => segments[i].Label is not "Livre" and not "Não contabilizado")
            .OrderByDescending(i => segments[i].Value)
            .Take(4)
            .ToList();
        foreach (var i in labelled)
        {
            var (s, e) = sweeps[i];
            var mid = (s + e) / 2;
            var anchor = P(view.Project(outer * 1.02, mid, Thickness + 10 + (Math.Sin((t * 1.1) + i) * 4)));
            DrawChip(dc, anchor, segments[i]);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var segments = Segments;
        if (segments is null)
        {
            return;
        }

        var (view, outer, inner) = Layout();
        var p = e.GetPosition(this);
        var dx = p.X - view.CenterX;
        var dy = (p.Y - (view.CenterY - Thickness)) / Tilt;
        var r = Math.Sqrt((dx * dx) + (dy * dy));
        var index = r >= inner && r <= outer ? HoloGeometry.SegmentAt(HoloGeometry.Sweeps(segments.Select(s => s.Value).ToList(), Rotation), Math.Atan2(dy, dx)) : -1;
        ToolTip = index >= 0 ? $"{segments[index].Label} · {segments[index].Detail}" : null;
    }

    private (DiscView View, double Outer, double Inner) Layout()
    {
        var outer = Math.Min(ActualWidth * 0.36, ActualHeight / (Tilt * 2 + 0.9));
        var view = new DiscView(ActualWidth / 2, (ActualHeight * 0.58) + (Thickness / 2), Tilt);
        return (view, outer, outer * 0.56);
    }

    private void DrawChip(DrawingContext dc, Point anchor, ChartSegment segment)
    {
        var text = ChartText.Create(this, segment.Label, 12, Brushes.White, semibold: true);
        var detail = ChartText.Create(this, segment.Detail.Split(' ')[0] + " " + segment.Detail.Split(' ')[1].TrimEnd(), 11, new SolidColorBrush(Color.FromRgb(0xA3, 0xAB, 0xBC)));
        var width = 30 + text.Width + 8 + detail.Width;
        var left = anchor.X > ActualWidth / 2 ? anchor.X + 6 : anchor.X - width - 6;
        left = Math.Clamp(left, 0, Math.Max(0, ActualWidth - width));
        var rect = new Rect(left, anchor.Y - 14, width, 28);
        var glass = new SolidColorBrush(Color.FromArgb(0xD9, 0x14, 0x18, 0x22));
        var border = new Pen(new SolidColorBrush(Color.FromArgb(0x33, 255, 255, 255)), 1);
        dc.DrawRoundedRectangle(glass, border, rect, 14, 14);
        var color = (segment.Brush as SolidColorBrush)?.Color ?? Teal;
        dc.DrawEllipse(new RadialGradientBrush(Color.FromArgb(0xAA, color.R, color.G, color.B), Color.FromArgb(0, color.R, color.G, color.B)), null, new Point(rect.Left + 15, rect.Top + 14), 8, 8);
        dc.DrawEllipse(segment.Brush, null, new Point(rect.Left + 15, rect.Top + 14), 3.5, 3.5);
        dc.DrawText(text, new Point(rect.Left + 26, rect.Top + 14 - (text.Height / 2)));
        dc.DrawText(detail, new Point(rect.Left + 26 + text.Width + 8, rect.Top + 14 - (detail.Height / 2)));
    }

    private static void DrawGlowRing(DrawingContext dc, DiscView view, double radius, double lift, Color color, double dashOffset)
    {
        var geometry = Ellipse(view, radius, lift);
        dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(0x26, color.R, color.G, color.B)), 8), geometry);
        var pen = new Pen(new SolidColorBrush(Color.FromArgb(0xB3, color.R, color.G, color.B)), 1.4)
        {
            DashStyle = new DashStyle([18, 6, 2, 6], dashOffset / 10),
            DashCap = PenLineCap.Round,
        };
        dc.DrawGeometry(null, pen, geometry);
    }

    private static Point P(Point2 p) => new(p.X, p.Y);

    private static EllipseGeometry Ellipse(DiscView view, double radius, double lift)
    {
        var c = view.Project(0, 0, lift);
        return new EllipseGeometry(new Point(c.X, c.Y), radius, radius * view.Tilt);
    }

    private static StreamGeometry Polygon(IReadOnlyList<Point2> points)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(new Point(points[0].X, points[0].Y), true, true);
            for (var i = 1; i < points.Count; i++)
            {
                ctx.LineTo(new Point(points[i].X, points[i].Y), true, false);
            }
        }

        g.Freeze();
        return g;
    }

    private static SolidColorBrush Shade(Brush brush, double factor)
    {
        var c = (brush as SolidColorBrush)?.Color ?? Colors.Gray;
        return new SolidColorBrush(Color.FromRgb((byte)(c.R * factor), (byte)(c.G * factor), (byte)(c.B * factor)));
    }
}

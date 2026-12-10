using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace DiskDoctor.App.Charts;

/// <summary>Composition donut (US-10.1). Hover shows the exact value; the center shows a key figure.</summary>
public sealed class DonutChart : FrameworkElement
{
    public static readonly DependencyProperty SegmentsProperty = DependencyProperty.Register(
        nameof(Segments), typeof(IReadOnlyList<ChartSegment>), typeof(DonutChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CenterTextProperty = DependencyProperty.Register(
        nameof(CenterText), typeof(string), typeof(DonutChart), new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CenterSubTextProperty = DependencyProperty.Register(
        nameof(CenterSubText), typeof(string), typeof(DonutChart), new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.AffectsRender));

    private int _hover = -1;

    public DonutChart()
    {
        ToolTipService.SetInitialShowDelay(this, 0);
        Cursor = Cursors.Arrow;
    }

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

    public double RingThickness { get; set; } = 22;

    protected override Size MeasureOverride(Size availableSize)
    {
        var side = Math.Min(double.IsInfinity(availableSize.Width) ? 220 : availableSize.Width, double.IsInfinity(availableSize.Height) ? 220 : availableSize.Height);
        return new Size(side, side);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var segments = Segments;
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        var outer = (Math.Min(ActualWidth, ActualHeight) / 2) - 2;
        var inner = outer - RingThickness;
        drawingContext.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (segments is null || outer <= 0)
        {
            return;
        }

        var total = segments.Sum(s => Math.Max(0, s.Value));
        if (total <= 0)
        {
            drawingContext.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromRgb(0xE2, 0xDF, 0xDA)), RingThickness), center, outer - (RingThickness / 2), outer - (RingThickness / 2));
        }
        else
        {
            var gap = new Pen(Brushes.White, 1.5);
            var angle = -90.0;
            for (var i = 0; i < segments.Count; i++)
            {
                var sweep = Math.Max(0, segments[i].Value) / total * 360;
                if (sweep <= 0)
                {
                    continue;
                }

                var grow = i == _hover ? 3 : 0;
                drawingContext.DrawGeometry(segments[i].Brush, gap, Arc(center, outer + grow, inner, angle, Math.Min(sweep, 359.99)));
                angle += sweep;
            }
        }

        var big = ChartText.Create(this, CenterText, 26, new SolidColorBrush(Color.FromRgb(0x1D, 0x1C, 0x1A)), semibold: true, family: "Segoe UI Variable Display, Segoe UI");
        var small = ChartText.Create(this, CenterSubText, 12, new SolidColorBrush(Color.FromRgb(0x5C, 0x58, 0x52)));
        drawingContext.DrawText(big, new Point(center.X - (big.Width / 2), center.Y - big.Height + 6));
        drawingContext.DrawText(small, new Point(center.X - (small.Width / 2), center.Y + 6));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var index = HitTest(e.GetPosition(this));
        if (index != _hover)
        {
            _hover = index;
            ToolTip = index >= 0 && Segments is { } s ? $"{s[index].Label} · {s[index].Detail}" : null;
            InvalidateVisual();
        }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = -1;
        ToolTip = null;
        InvalidateVisual();
    }

    private int HitTest(Point p)
    {
        var segments = Segments;
        if (segments is null)
        {
            return -1;
        }

        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        var outer = (Math.Min(ActualWidth, ActualHeight) / 2) - 2;
        var dx = p.X - center.X;
        var dy = p.Y - center.Y;
        var r = Math.Sqrt((dx * dx) + (dy * dy));
        if (r < outer - RingThickness || r > outer + 3)
        {
            return -1;
        }

        var deg = (Math.Atan2(dy, dx) * 180 / Math.PI) + 90;
        if (deg < 0)
        {
            deg += 360;
        }

        var total = segments.Sum(s => Math.Max(0, s.Value));
        var acc = 0.0;
        for (var i = 0; i < segments.Count; i++)
        {
            acc += Math.Max(0, segments[i].Value) / total * 360;
            if (deg <= acc)
            {
                return i;
            }
        }

        return -1;
    }

    private static StreamGeometry Arc(Point c, double outer, double inner, double startDeg, double sweepDeg)
    {
        static Point At(Point c, double r, double deg)
        {
            var rad = deg * Math.PI / 180;
            return new Point(c.X + (r * Math.Cos(rad)), c.Y + (r * Math.Sin(rad)));
        }

        var end = startDeg + sweepDeg;
        var large = sweepDeg > 180;
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(At(c, outer, startDeg), true, true);
            ctx.ArcTo(At(c, outer, end), new Size(outer, outer), 0, large, SweepDirection.Clockwise, true, true);
            ctx.LineTo(At(c, inner, end), true, true);
            ctx.ArcTo(At(c, inner, startDeg), new Size(inner, inner), 0, large, SweepDirection.Counterclockwise, true, true);
        }

        g.Freeze();
        return g;
    }
}

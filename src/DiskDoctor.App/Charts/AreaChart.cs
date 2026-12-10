using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

using DiskDoctor.Domain.Common;

namespace DiskDoctor.App.Charts;

/// <summary>Free-space evolution (US-4.3). Y axis in bytes, X axis in dates; a table alternative is shown next to it.</summary>
public sealed class AreaChart : FrameworkElement
{
    public static readonly DependencyProperty PointsProperty = DependencyProperty.Register(
        nameof(Points), typeof(IReadOnlyList<ChartPoint>), typeof(AreaChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly CultureInfo Pt = CultureInfo.GetCultureInfo("pt-PT");
    private int _hover = -1;

    public AreaChart() => System.Windows.Controls.ToolTipService.SetInitialShowDelay(this, 0);

    public IReadOnlyList<ChartPoint>? Points
    {
        get => (IReadOnlyList<ChartPoint>?)GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        drawingContext.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        var points = Points;
        var meta = new SolidColorBrush(Color.FromRgb(0x8A, 0x93, 0xA6));
        var grid = new Pen(new SolidColorBrush(Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF)), 1);
        var accent = Color.FromRgb(0x5E, 0xEA, 0xD4);
        if (points is null || points.Count < 2)
        {
            var empty = ChartText.Create(this, "São precisos pelo menos 2 snapshots para mostrar a evolução.", 12, meta);
            drawingContext.DrawText(empty, new Point((ActualWidth - empty.Width) / 2, (ActualHeight - empty.Height) / 2));
            return;
        }

        var plot = PlotArea();
        var (min, max) = (points.Min(p => p.Y), points.Max(p => p.Y));
        var pad = Math.Max((max - min) * 0.15, max * 0.02);
        min = Math.Max(0, min - pad);
        max += pad;

        for (var i = 0; i <= 3; i++)
        {
            var value = min + ((max - min) * i / 3);
            var y = plot.Bottom - (plot.Height * i / 3);
            drawingContext.DrawLine(grid, new Point(plot.Left, y), new Point(plot.Right, y));
            var label = ChartText.Create(this, ByteFormatter.Format((long)value), 11, meta);
            drawingContext.DrawText(label, new Point(plot.Left - label.Width - 8, y - (label.Height / 2)));
        }

        var coords = points.Select((p, i) => Map(p, i, points, plot, min, max)).ToList();
        var area = new StreamGeometry();
        using (var ctx = area.Open())
        {
            ctx.BeginFigure(new Point(coords[0].X, plot.Bottom), true, true);
            foreach (var c in coords)
            {
                ctx.LineTo(c, true, true);
            }

            ctx.LineTo(new Point(coords[^1].X, plot.Bottom), true, true);
        }

        drawingContext.DrawGeometry(new LinearGradientBrush(Color.FromArgb(0x55, accent.R, accent.G, accent.B), Color.FromArgb(0, accent.R, accent.G, accent.B), 90), null, area);
        var glowPen = new Pen(new SolidColorBrush(Color.FromArgb(0x40, accent.R, accent.G, accent.B)), 8) { LineJoin = PenLineJoin.Round };
        for (var i = 1; i < coords.Count; i++)
        {
            drawingContext.DrawLine(glowPen, coords[i - 1], coords[i]);
        }

        var line = new Pen(new SolidColorBrush(accent), 2) { LineJoin = PenLineJoin.Round };
        for (var i = 1; i < coords.Count; i++)
        {
            drawingContext.DrawLine(line, coords[i - 1], coords[i]);
        }

        for (var i = 0; i < coords.Count; i++)
        {
            drawingContext.DrawEllipse(new SolidColorBrush(Color.FromRgb(0x07, 0x08, 0x0C)), new Pen(new SolidColorBrush(accent), 2), coords[i], i == _hover ? 5 : 3.5, i == _hover ? 5 : 3.5);
        }

        var step = Math.Max(1, (int)Math.Ceiling(points.Count / Math.Max(1, plot.Width / 90)));
        for (var i = 0; i < points.Count; i += step)
        {
            var label = ChartText.Create(this, points[i].X.ToLocalTime().ToString("d MMM", Pt), 11, meta);
            drawingContext.DrawText(label, new Point(coords[i].X - (label.Width / 2), plot.Bottom + 6));
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var points = Points;
        if (points is null || points.Count < 2)
        {
            return;
        }

        var plot = PlotArea();
        var x = e.GetPosition(this).X;
        var index = (int)Math.Round((x - plot.Left) / plot.Width * (points.Count - 1));
        index = Math.Clamp(index, 0, points.Count - 1);
        if (index != _hover)
        {
            _hover = index;
            ToolTip = $"{points[index].X.ToLocalTime().ToString("d MMM yyyy, HH:mm", Pt)} · livre {ByteFormatter.Format((long)points[index].Y)}";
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

    private Rect PlotArea() => new(72, 8, Math.Max(10, ActualWidth - 84), Math.Max(10, ActualHeight - 34));

    private static Point Map(ChartPoint p, int index, IReadOnlyList<ChartPoint> all, Rect plot, double min, double max)
    {
        var x = plot.Left + (plot.Width * index / Math.Max(1, all.Count - 1));
        var y = plot.Bottom - (plot.Height * (p.Y - min) / Math.Max(1, max - min));
        return new Point(x, y);
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

using DiskDoctor.Domain.Visualization;

namespace DiskDoctor.App.Charts;

/// <summary>
/// Occupancy block map (US-10.1): a grid where each block is 1/(Columns*Rows) of the volume, coloured
/// by group with the largest-remainder method. Proportional, not physical cluster positions.
/// </summary>
public sealed class BlockMap : FrameworkElement
{
    public static readonly DependencyProperty SegmentsProperty = DependencyProperty.Register(
        nameof(Segments), typeof(IReadOnlyList<ChartSegment>), typeof(BlockMap),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsMeasure));

    private int[] _cellSegment = [];
    private int _hoverSegment = -1;

    public BlockMap() => ToolTipService.SetInitialShowDelay(this, 0);

    public IReadOnlyList<ChartSegment>? Segments
    {
        get => (IReadOnlyList<ChartSegment>?)GetValue(SegmentsProperty);
        set => SetValue(SegmentsProperty, value);
    }

    public int Columns { get; set; } = 40;

    public int Rows { get; set; } = 12;

    public double Gap { get; set; } = 2;

    public int CellCount => Columns * Rows;

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 520 : availableSize.Width;
        var cell = CellSize(width);
        return new Size(width, (Rows * (cell + Gap)) - Gap);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        drawingContext.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        var segments = Segments;
        if (segments is null || segments.Count == 0)
        {
            return;
        }

        var counts = WaffleAllocator.Allocate(segments.Select(s => (long)Math.Max(0, s.Value)).ToList(), CellCount);
        _cellSegment = new int[CellCount];
        var k = 0;
        for (var s = 0; s < counts.Length; s++)
        {
            for (var n = 0; n < counts[s] && k < CellCount; n++)
            {
                _cellSegment[k++] = s;
            }
        }

        var cell = CellSize(ActualWidth);
        var dim = new SolidColorBrush(Color.FromArgb(0x99, 0xFF, 0xFF, 0xFF));
        dim.Freeze();
        for (var i = 0; i < k; i++)
        {
            // Column-major fill reads like a bar: the disk fills from left to right.
            var col = i / Rows;
            var row = i % Rows;
            var rect = new Rect(col * (cell + Gap), row * (cell + Gap), cell, cell);
            var segment = _cellSegment[i];
            drawingContext.DrawRoundedRectangle(segments[segment].Brush, null, rect, 1.5, 1.5);
            if (_hoverSegment >= 0 && segment != _hoverSegment)
            {
                drawingContext.DrawRoundedRectangle(dim, null, rect, 1.5, 1.5);
            }
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var p = e.GetPosition(this);
        var cell = CellSize(ActualWidth);
        var col = (int)(p.X / (cell + Gap));
        var row = (int)(p.Y / (cell + Gap));
        var index = (col * Rows) + row;
        var segment = col >= 0 && col < Columns && row >= 0 && row < Rows && index < _cellSegment.Length ? _cellSegment[index] : -1;
        if (segment != _hoverSegment)
        {
            _hoverSegment = segment;
            ToolTip = segment >= 0 && Segments is { } s ? $"{s[segment].Label} · {s[segment].Detail}" : null;
            InvalidateVisual();
        }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _hoverSegment = -1;
        ToolTip = null;
        InvalidateVisual();
    }

    private double CellSize(double width) => Math.Max(3, (width - ((Columns - 1) * Gap)) / Columns);
}

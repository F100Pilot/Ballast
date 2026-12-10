using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

using DiskDoctor.Domain.Visualization;

namespace DiskDoctor.App.Charts;

/// <summary>Squarified treemap of the current folder (US-10.1). Click a block to drill down.</summary>
public sealed class Treemap : FrameworkElement
{
    public static readonly DependencyProperty ItemsProperty = DependencyProperty.Register(
        nameof(Items), typeof(IReadOnlyList<TreemapItem>), typeof(Treemap),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ActivateCommandProperty = DependencyProperty.Register(
        nameof(ActivateCommand), typeof(ICommand), typeof(Treemap));

    private static readonly LinearGradientBrush Depth = CreateDepth();
    private IReadOnlyList<LayoutRect> _rects = [];
    private int _hover = -1;

    public Treemap()
    {
        ToolTipService.SetInitialShowDelay(this, 0);
        Cursor = Cursors.Hand;
    }

    public IReadOnlyList<TreemapItem>? Items
    {
        get => (IReadOnlyList<TreemapItem>?)GetValue(ItemsProperty);
        set => SetValue(ItemsProperty, value);
    }

    public ICommand? ActivateCommand
    {
        get => (ICommand?)GetValue(ActivateCommandProperty);
        set => SetValue(ActivateCommandProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        drawingContext.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        var items = Items;
        if (items is null || items.Count == 0 || ActualWidth <= 0 || ActualHeight <= 0)
        {
            _rects = [];
            return;
        }

        _rects = SquarifiedTreemap.Layout(items.Select(i => i.Value).ToList(), new LayoutRect(0, 0, ActualWidth, ActualHeight));
        var gap = new Pen(new SolidColorBrush(Color.FromRgb(0x07, 0x08, 0x0C)), 2);
        gap.Freeze();
        var hoverPen = new Pen(Brushes.White, 2);
        hoverPen.Freeze();
        for (var i = 0; i < items.Count; i++)
        {
            var r = _rects[i];
            if (r.Width < 1 || r.Height < 1)
            {
                continue;
            }

            var rect = new Rect(r.X, r.Y, r.Width, r.Height);
            drawingContext.DrawRoundedRectangle(items[i].Brush, gap, rect, 6, 6);

            // Depth: light from the top, shade towards the bottom.
            drawingContext.DrawRoundedRectangle(Depth, null, rect, 6, 6);

            // Composition strip (type mix) along the bottom edge.
            if (items[i].Mix.Count > 1 && r.Height > 24 && r.Width > 24)
            {
                var x = r.X + 4;
                var strip = r.Width - 8;
                foreach (var (brush, fraction) in items[i].Mix)
                {
                    var w = strip * fraction;
                    if (w >= 1)
                    {
                        drawingContext.DrawRectangle(brush, null, new Rect(x, r.Y + r.Height - 9, w, 4));
                    }

                    x += w;
                }
            }
            if (i == _hover)
            {
                rect.Inflate(-2, -2);
                drawingContext.DrawRectangle(null, hoverPen, rect);
            }

            if (r.Width > 70 && r.Height > 34)
            {
                var fg = ChartText.OnFill(items[i].Brush);
                var name = ChartText.Create(this, items[i].Label, 12, fg, semibold: true);
                name.MaxTextWidth = r.Width - 16;
                name.MaxLineCount = 1;
                name.Trimming = TextTrimming.CharacterEllipsis;
                var detail = ChartText.Create(this, items[i].Detail, 11, fg);
                detail.MaxTextWidth = r.Width - 16;
                detail.MaxLineCount = 1;
                detail.Trimming = TextTrimming.CharacterEllipsis;
                drawingContext.DrawText(name, new Point(r.X + 8, r.Y + 6));
                if (r.Height > 50)
                {
                    drawingContext.DrawText(detail, new Point(r.X + 8, r.Y + 22));
                }
            }
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var index = HitTest(e.GetPosition(this));
        if (index != _hover)
        {
            _hover = index;
            ToolTip = index >= 0 && Items is { } items ? $"{items[index].Label}\n{items[index].Detail}" : null;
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

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        var index = HitTest(e.GetPosition(this));
        if (index >= 0 && Items is { } items && ActivateCommand is { } cmd && cmd.CanExecute(items[index].Tag))
        {
            cmd.Execute(items[index].Tag);
        }
    }

    private static LinearGradientBrush CreateDepth()
    {
        var b = new LinearGradientBrush(Color.FromArgb(0x2E, 255, 255, 255), Color.FromArgb(0x47, 0, 0, 0), 90);
        b.Freeze();
        return b;
    }

    private int HitTest(Point p)
    {
        for (var i = 0; i < _rects.Count; i++)
        {
            var r = _rects[i];
            if (p.X >= r.X && p.X < r.X + r.Width && p.Y >= r.Y && p.Y < r.Y + r.Height)
            {
                return i;
            }
        }

        return -1;
    }
}

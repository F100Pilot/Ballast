using System.Windows;
using System.Windows.Media;

namespace DiskDoctor.App.Charts;

/// <summary>Horizontal bar cell: Fraction of the available width. Used for deltas and size columns.</summary>
public sealed class BarCell : FrameworkElement
{
    public static readonly DependencyProperty FractionProperty = DependencyProperty.Register(
        nameof(Fraction), typeof(double), typeof(BarCell), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill), typeof(Brush), typeof(BarCell), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SecondaryFractionProperty = DependencyProperty.Register(
        nameof(SecondaryFraction), typeof(double), typeof(BarCell), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty RightToLeftProperty = DependencyProperty.Register(
        nameof(RightToLeft), typeof(bool), typeof(BarCell), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Fraction
    {
        get => (double)GetValue(FractionProperty);
        set => SetValue(FractionProperty, value);
    }

    /// <summary>Optional second (lighter) part, e.g. bytes shared by hardlinks.</summary>
    public double SecondaryFraction
    {
        get => (double)GetValue(SecondaryFractionProperty);
        set => SetValue(SecondaryFractionProperty, value);
    }

    public Brush Fill
    {
        get => (Brush)GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    public bool RightToLeft
    {
        get => (bool)GetValue(RightToLeftProperty);
        set => SetValue(RightToLeftProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize) => new(0, 8);

    protected override void OnRender(DrawingContext drawingContext)
    {
        var h = Math.Min(8, ActualHeight);
        var y = (ActualHeight - h) / 2;
        var w = ActualWidth * Math.Clamp(Fraction, 0, 1);
        var w2 = ActualWidth * Math.Clamp(SecondaryFraction, 0, 1);
        if (w > 0)
        {
            drawingContext.DrawRoundedRectangle(Fill, null, new Rect(RightToLeft ? ActualWidth - w : 0, y, Math.Max(2, w), h), 2, 2);
        }

        if (w2 > 0)
        {
            var hatch = Fill.Clone();
            hatch.Opacity = 0.3;
            drawingContext.DrawRoundedRectangle(hatch, null, new Rect(w, y, w2, h), 2, 2);
        }
    }
}

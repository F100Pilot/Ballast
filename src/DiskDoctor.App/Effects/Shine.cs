using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace DiskDoctor.App.Effects;

/// <summary>
/// Attached property: a specular light band sweeps across the element when the pointer enters it
/// (ui-design.md v2 "luz especular"). Drawn in an adorner so it works on any element, clipped to its corners.
/// </summary>
public static class Shine
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(Shine), new PropertyMetadata(false, OnChanged));

    public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element || e.NewValue is not true)
        {
            return;
        }

        element.Loaded += (_, _) => Attach(element);
    }

    private static void Attach(FrameworkElement element)
    {
        if (!Motion.Decorations || AdornerLayer.GetAdornerLayer(element) is not { } layer)
        {
            return;
        }

        if (layer.GetAdorners(element)?.OfType<ShineAdorner>().Any() == true)
        {
            return;
        }

        var adorner = new ShineAdorner(element);
        layer.Add(adorner);
        element.MouseEnter += (_, _) => adorner.Sweep();
    }

    private sealed class ShineAdorner : Adorner
    {
        private static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(
            nameof(Progress), typeof(double), typeof(ShineAdorner), new FrameworkPropertyMetadata(-1.0, FrameworkPropertyMetadataOptions.AffectsRender));

        public ShineAdorner(UIElement adorned)
            : base(adorned) => IsHitTestVisible = false;

        private double Progress
        {
            get => (double)GetValue(ProgressProperty);
            set => SetValue(ProgressProperty, value);
        }

        public void Sweep()
        {
            if (!Motion.Enabled)
            {
                return;
            }

            BeginAnimation(ProgressProperty, new DoubleAnimation(-0.3, 1.3, TimeSpan.FromMilliseconds(1100))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop,
            });
        }

        protected override void OnRender(DrawingContext drawingContext)
        {
            var p = Progress;
            if (p <= -0.3 || p >= 1.3)
            {
                return;
            }

            var size = AdornedElement.RenderSize;
            var radius = AdornedElement is Border b ? b.CornerRadius.TopLeft : 0;
            drawingContext.PushClip(new RectangleGeometry(new Rect(size), radius, radius));
            var x = p * size.Width;
            var band = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(1, 0),
                GradientStops =
                {
                    new GradientStop(Color.FromArgb(0, 255, 255, 255), 0),
                    new GradientStop(Color.FromArgb(26, 255, 255, 255), 0.5),
                    new GradientStop(Color.FromArgb(0, 255, 255, 255), 1),
                },
            };
            drawingContext.PushTransform(new RotateTransform(14, x, size.Height / 2));
            drawingContext.DrawRectangle(band, null, new Rect(x - 70, -size.Height, 140, size.Height * 3));
            drawingContext.Pop();
            drawingContext.Pop();
        }
    }
}

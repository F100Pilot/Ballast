using System.Windows.Media;

namespace DiskDoctor.App.Charts;

public sealed record ChartSegment(string Label, double Value, Brush Brush, string Detail);

public sealed record ChartPoint(DateTime X, double Y);

public sealed record TreemapItem(string Label, double Value, Brush Brush, string Detail, object? Tag)
{
    /// <summary>Optional composition strip drawn at the bottom of the block (e.g. bytes per content type).</summary>
    public IReadOnlyList<(Brush Brush, double Fraction)> Mix { get; init; } = [];
}

internal static class ChartText
{
    public static FormattedText Create(Visual visual, string text, double size, Brush brush, bool semibold = false, string family = "Segoe UI Variable Text, Segoe UI")
    {
        var dpi = VisualTreeHelper.GetDpi(visual).PixelsPerDip;
        var typeface = new Typeface(new FontFamily(family), System.Windows.FontStyles.Normal, semibold ? System.Windows.FontWeights.SemiBold : System.Windows.FontWeights.Normal, System.Windows.FontStretches.Normal);
        return new FormattedText(text, System.Globalization.CultureInfo.GetCultureInfo("pt-PT"), System.Windows.FlowDirection.LeftToRight, typeface, size, brush, dpi);
    }

    /// <summary>Picks dark or white text for legibility on a fill color (WCAG relative luminance).</summary>
    public static Brush OnFill(Brush fill)
    {
        if (fill is not SolidColorBrush s)
        {
            return Brushes.White;
        }

        static double Channel(byte c)
        {
            var v = c / 255.0;
            return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }

        var l = (0.2126 * Channel(s.Color.R)) + (0.7152 * Channel(s.Color.G)) + (0.0722 * Channel(s.Color.B));
        var contrastWhite = 1.05 / (l + 0.05);
        var contrastDark = (l + 0.05) / 0.0617; // #1D1C1A
        return contrastWhite >= contrastDark ? Brushes.White : new SolidColorBrush(Color.FromRgb(0x1D, 0x1C, 0x1A));
    }
}

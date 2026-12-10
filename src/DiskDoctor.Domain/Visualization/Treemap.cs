namespace DiskDoctor.Domain.Visualization;

public readonly record struct LayoutRect(double X, double Y, double Width, double Height)
{
    public double Area => Width * Height;
}

/// <summary>Squarified treemap layout (Bruls, Huizing, van Wijk 2000). Output order matches input order.</summary>
public static class SquarifiedTreemap
{
    public static IReadOnlyList<LayoutRect> Layout(IReadOnlyList<double> values, LayoutRect bounds)
    {
        ArgumentNullException.ThrowIfNull(values);
        var result = new LayoutRect[values.Count];
        var total = values.Where(v => v > 0).Sum();
        if (values.Count == 0 || total <= 0 || bounds.Width <= 0 || bounds.Height <= 0)
        {
            return result;
        }

        var scale = bounds.Area / total;
        var order = Enumerable.Range(0, values.Count).Where(i => values[i] > 0).OrderByDescending(i => values[i]).ToList();
        var areas = order.Select(i => values[i] * scale).ToList();

        var free = bounds;
        var start = 0;
        while (start < order.Count)
        {
            var side = Math.Min(free.Width, free.Height);
            var end = start + 1;
            var worst = Worst(areas, start, end, side);
            while (end < order.Count)
            {
                var next = Worst(areas, start, end + 1, side);
                if (next > worst)
                {
                    break;
                }

                worst = next;
                end++;
            }

            free = PlaceRow(areas, order, start, end, free, result);
            start = end;
        }

        return result;
    }

    private static double Worst(List<double> areas, int start, int end, double side)
    {
        double sum = 0, max = double.MinValue, min = double.MaxValue;
        for (var i = start; i < end; i++)
        {
            sum += areas[i];
            max = Math.Max(max, areas[i]);
            min = Math.Min(min, areas[i]);
        }

        var s2 = side * side;
        var sum2 = sum * sum;
        return Math.Max(s2 * max / sum2, sum2 / (s2 * min));
    }

    private static LayoutRect PlaceRow(List<double> areas, List<int> order, int start, int end, LayoutRect free, LayoutRect[] result)
    {
        var rowArea = 0.0;
        for (var i = start; i < end; i++)
        {
            rowArea += areas[i];
        }

        if (free.Width >= free.Height)
        {
            // Vertical strip on the left.
            var width = rowArea / free.Height;
            var y = free.Y;
            for (var i = start; i < end; i++)
            {
                var h = areas[i] / width;
                result[order[i]] = new LayoutRect(free.X, y, width, h);
                y += h;
            }

            return new LayoutRect(free.X + width, free.Y, Math.Max(0, free.Width - width), free.Height);
        }

        // Horizontal strip on top.
        var height = rowArea / free.Width;
        var x = free.X;
        for (var i = start; i < end; i++)
        {
            var w = areas[i] / height;
            result[order[i]] = new LayoutRect(x, free.Y, w, height);
            x += w;
        }

        return new LayoutRect(free.X, free.Y + height, free.Width, Math.Max(0, free.Height - height));
    }
}

/// <summary>Allocates a fixed number of cells proportionally (largest remainder / Hamilton method).</summary>
public static class WaffleAllocator
{
    public static int[] Allocate(IReadOnlyList<long> values, int cells)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentOutOfRangeException.ThrowIfNegative(cells);
        var counts = new int[values.Count];
        var total = values.Where(v => v > 0).Sum(v => (double)v);
        if (total <= 0 || cells == 0)
        {
            return counts;
        }

        var remainders = new (int Index, double Remainder)[values.Count];
        var assigned = 0;
        for (var i = 0; i < values.Count; i++)
        {
            var exact = values[i] > 0 ? values[i] / total * cells : 0;
            counts[i] = (int)Math.Floor(exact);
            assigned += counts[i];
            remainders[i] = (i, exact - counts[i]);
        }

        foreach (var (index, _) in remainders.Where(r => values[r.Index] > 0).OrderByDescending(r => r.Remainder).ThenBy(r => r.Index).Take(cells - assigned))
        {
            counts[index]++;
        }

        return counts;
    }
}

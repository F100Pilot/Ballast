namespace DiskDoctor.Domain.Visualization;

public readonly record struct Point2(double X, double Y);

/// <summary>A disc seen from above at an angle, as used by the holographic platter chart.</summary>
/// <param name="CenterX">Screen x of the disc centre.</param>
/// <param name="CenterY">Screen y of the disc centre at lift 0.</param>
/// <param name="Tilt">Vertical squash: 1 = seen from straight above, 0 = edge-on.</param>
public readonly record struct DiscView(double CenterX, double CenterY, double Tilt)
{
    /// <summary>Projects a point of the disc (polar coordinates) raised by <paramref name="lift"/> pixels.</summary>
    public Point2 Project(double radius, double angle, double lift = 0) =>
        new(CenterX + (radius * Math.Cos(angle)), CenterY + (radius * Tilt * Math.Sin(angle)) - lift);
}

/// <summary>
/// Pure geometry for the 3D "holographic platter" (ui-design.md v2): angular sweeps from values, ring
/// segment faces and the walls that are visible from the viewer. Screen y grows downwards, so the half of
/// the disc with sin(angle) &gt; 0 faces the viewer.
/// </summary>
public static class HoloGeometry
{
    public const double FullTurn = Math.PI * 2;

    /// <summary>Start/end angles (radians) proportional to the values, starting at <paramref name="rotation"/>.</summary>
    public static IReadOnlyList<(double Start, double End)> Sweeps(IReadOnlyList<double> values, double rotation)
    {
        ArgumentNullException.ThrowIfNull(values);
        var total = values.Where(v => v > 0).Sum();
        var result = new (double, double)[values.Count];
        var angle = rotation;
        for (var i = 0; i < values.Count; i++)
        {
            var sweep = total <= 0 || values[i] <= 0 ? 0 : values[i] / total * FullTurn;
            result[i] = (angle, angle + sweep);
            angle += sweep;
        }

        return result;
    }

    /// <summary>Top face of a ring segment: outer arc from start to end, then inner arc back.</summary>
    public static IReadOnlyList<Point2> RingFace(DiscView view, double outer, double inner, double start, double end, double lift, int steps = 24)
    {
        var points = new List<Point2>((steps + 1) * 2);
        for (var i = 0; i <= steps; i++)
        {
            points.Add(view.Project(outer, Lerp(start, end, (double)i / steps), lift));
        }

        for (var i = steps; i >= 0; i--)
        {
            points.Add(view.Project(inner, Lerp(start, end, (double)i / steps), lift));
        }

        return points;
    }

    /// <summary>
    /// The visible part of a vertical wall of radius <paramref name="radius"/> between two lifts.
    /// Outer walls are visible on the front half (sin &gt; 0); inner walls (seen through the hole) on the back half.
    /// Returns null when no part of the segment is visible.
    /// </summary>
    public static IReadOnlyList<Point2>? Wall(DiscView view, double radius, double start, double end, double bottomLift, double topLift, bool outerWall, int steps = 24)
    {
        var (from, to) = VisibleRange(start, end, outerWall);
        if (to - from <= 1e-9)
        {
            return null;
        }

        var points = new List<Point2>((steps + 1) * 2);
        for (var i = 0; i <= steps; i++)
        {
            points.Add(view.Project(radius, Lerp(from, to, (double)i / steps), topLift));
        }

        for (var i = steps; i >= 0; i--)
        {
            points.Add(view.Project(radius, Lerp(from, to, (double)i / steps), bottomLift));
        }

        return points;
    }

    /// <summary>Which segment index contains the angle (radians, any turn), or -1.</summary>
    public static int SegmentAt(IReadOnlyList<(double Start, double End)> sweeps, double angle)
    {
        ArgumentNullException.ThrowIfNull(sweeps);
        for (var i = 0; i < sweeps.Count; i++)
        {
            var (s, e) = sweeps[i];
            if (e - s <= 0)
            {
                continue;
            }

            var a = Normalize(angle - s);
            if (a < e - s)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>Wraps an angle into [0, 2π).</summary>
    public static double Normalize(double angle)
    {
        var a = angle % FullTurn;
        return a < 0 ? a + FullTurn : a;
    }

    private static (double From, double To) VisibleRange(double start, double end, bool front)
    {
        // Visible window: [0, π] for the front, [π, 2π] for the back, in the same turn as start.
        var turn = Math.Floor(start / FullTurn) * FullTurn;
        var best = (0.0, 0.0);
        for (var k = -1; k <= 1; k++)
        {
            var windowStart = turn + (k * FullTurn) + (front ? 0 : Math.PI);
            var windowEnd = windowStart + Math.PI;
            var from = Math.Max(start, windowStart);
            var to = Math.Min(end, windowEnd);
            if (to - from > best.Item2 - best.Item1)
            {
                best = (from, to);
            }
        }

        return best;
    }

    private static double Lerp(double a, double b, double t) => a + ((b - a) * t);
}

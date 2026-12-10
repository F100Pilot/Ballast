using DiskDoctor.Domain.Visualization;

namespace DiskDoctor.Domain.Tests.Visualization;

[Trait("Story", "US-10.1")]
public sealed class HoloGeometryTests
{
    private static readonly DiscView View = new(100, 100, 0.5);

    [Fact]
    public void Projection_squashes_the_vertical_axis_and_lifts()
    {
        var right = View.Project(40, 0, lift: 10);
        var front = View.Project(40, Math.PI / 2);

        Assert.Equal(140, right.X, 6);
        Assert.Equal(90, right.Y, 6);
        Assert.Equal(100, front.X, 6);
        Assert.Equal(120, front.Y, 6); // 40 * 0.5 tilt, towards the viewer
    }

    [Fact]
    public void Sweeps_are_proportional_contiguous_and_cover_a_full_turn()
    {
        var sweeps = HoloGeometry.Sweeps([1, 3, 0, 4], rotation: 0.5);

        Assert.Equal(0.5, sweeps[0].Start, 9);
        Assert.Equal(HoloGeometry.FullTurn / 8, sweeps[0].End - sweeps[0].Start, 9);
        Assert.Equal(sweeps[1].End, sweeps[2].Start, 9);
        Assert.Equal(0, sweeps[2].End - sweeps[2].Start, 9); // zero value: empty sweep
        Assert.Equal(0.5 + HoloGeometry.FullTurn, sweeps[3].End, 9);
    }

    [Fact]
    public void Sweeps_of_nothing_are_empty()
    {
        Assert.All(HoloGeometry.Sweeps([0, 0], 0), s => Assert.Equal(s.Start, s.End));
    }

    [Fact]
    public void Ring_face_runs_outer_arc_then_inner_arc_back()
    {
        var face = HoloGeometry.RingFace(View, 40, 20, 0, Math.PI / 2, lift: 0, steps: 4);

        Assert.Equal(10, face.Count);
        Assert.Equal(View.Project(40, 0), face[0]);
        Assert.Equal(View.Project(40, Math.PI / 2), face[4]);
        Assert.Equal(View.Project(20, Math.PI / 2), face[5]);
        Assert.Equal(View.Project(20, 0), face[^1]);
    }

    [Fact]
    public void Outer_wall_is_only_visible_on_the_front_half()
    {
        Assert.NotNull(HoloGeometry.Wall(View, 40, 0.2, 1.0, 0, 10, outerWall: true));
        Assert.Null(HoloGeometry.Wall(View, 40, Math.PI + 0.2, Math.PI + 1.0, 0, 10, outerWall: true));
    }

    [Fact]
    public void Inner_wall_is_only_visible_on_the_back_half()
    {
        Assert.Null(HoloGeometry.Wall(View, 20, 0.2, 1.0, 0, 10, outerWall: false));
        Assert.NotNull(HoloGeometry.Wall(View, 20, Math.PI + 0.2, Math.PI + 1.0, 0, 10, outerWall: false));
    }

    [Fact]
    public void Wall_is_clipped_to_the_visible_window_even_across_turns()
    {
        // Segment from -0.5 to 0.5 rad: only [0, 0.5] faces the viewer.
        var wall = HoloGeometry.Wall(View, 40, -0.5, 0.5, 0, 10, outerWall: true, steps: 2)!;

        Assert.Equal(View.Project(40, 0, 10), wall[0]);
        Assert.Equal(View.Project(40, 0.5, 10), wall[2]);

        // Rotated by whole turns: same visibility.
        Assert.NotNull(HoloGeometry.Wall(View, 40, (4 * Math.PI) + 0.2, (4 * Math.PI) + 1, 0, 10, outerWall: true));
    }

    [Fact]
    public void Segment_lookup_honours_rotation_and_wraps()
    {
        var sweeps = HoloGeometry.Sweeps([1, 1, 2], rotation: 1);

        Assert.Equal(0, HoloGeometry.SegmentAt(sweeps, 1.1));
        Assert.Equal(1, HoloGeometry.SegmentAt(sweeps, 1 + (Math.PI / 2) + 0.1));
        Assert.Equal(2, HoloGeometry.SegmentAt(sweeps, 0.9)); // just before rotation: last segment
        Assert.Equal(2, HoloGeometry.SegmentAt(sweeps, 0.9 + (2 * HoloGeometry.FullTurn)));
        Assert.Equal(-1, HoloGeometry.SegmentAt(HoloGeometry.Sweeps([0], 0), 1));
        Assert.Equal(HoloGeometry.FullTurn - 1, HoloGeometry.Normalize(-1), 9);
    }
}

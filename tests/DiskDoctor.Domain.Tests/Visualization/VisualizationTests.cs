using DiskDoctor.Domain.Rules;
using DiskDoctor.Domain.Scanning;
using DiskDoctor.Domain.Tests.Support;
using DiskDoctor.Domain.Visualization;

namespace DiskDoctor.Domain.Tests.Visualization;

[Trait("Story", "US-10.1")]
public sealed class VisualizationTests
{
    [Theory]
    [InlineData(new double[] { 6, 6, 4, 3, 2, 2, 1 })]
    [InlineData(new double[] { 1000, 1, 1, 1 })]
    [InlineData(new double[] { 5 })]
    [InlineData(new double[] { 3, 0, 7 })]
    public void Treemap_areas_are_proportional_and_inside_bounds(double[] values)
    {
        var bounds = new LayoutRect(10, 20, 600, 400);

        var rects = SquarifiedTreemap.Layout(values, bounds);

        var total = values.Sum();
        for (var i = 0; i < values.Length; i++)
        {
            var expected = values[i] / total * bounds.Area;
            Assert.InRange(rects[i].Area, expected - (bounds.Area * 0.01), expected + (bounds.Area * 0.01));
            if (values[i] > 0)
            {
                Assert.True(rects[i].X >= bounds.X - 1e-6 && rects[i].Y >= bounds.Y - 1e-6);
                Assert.True(rects[i].X + rects[i].Width <= bounds.X + bounds.Width + 1e-6);
                Assert.True(rects[i].Y + rects[i].Height <= bounds.Y + bounds.Height + 1e-6);
            }
        }
    }

    [Fact]
    public void Treemap_rectangles_do_not_overlap()
    {
        var rects = SquarifiedTreemap.Layout([50, 25, 12, 8, 3, 2], new LayoutRect(0, 0, 300, 200));

        for (var i = 0; i < rects.Count; i++)
        {
            for (var j = i + 1; j < rects.Count; j++)
            {
                var a = rects[i];
                var b = rects[j];
                var overlapW = Math.Min(a.X + a.Width, b.X + b.Width) - Math.Max(a.X, b.X);
                var overlapH = Math.Min(a.Y + a.Height, b.Y + b.Height) - Math.Max(a.Y, b.Y);
                Assert.False(overlapW > 1e-6 && overlapH > 1e-6, $"{i} overlaps {j}");
            }
        }
    }

    [Fact]
    public void Treemap_handles_empty_and_degenerate_input()
    {
        Assert.Empty(SquarifiedTreemap.Layout([], new LayoutRect(0, 0, 10, 10)));
        Assert.All(SquarifiedTreemap.Layout([1, 2], new LayoutRect(0, 0, 0, 10)), r => Assert.Equal(0, r.Area));
    }

    [Theory]
    [InlineData(new long[] { 1, 1, 1 }, 480)]
    [InlineData(new long[] { 900, 50, 49, 1 }, 480)]
    [InlineData(new long[] { 7, 0, 3 }, 10)]
    [InlineData(new long[] { 1, 1, 1 }, 2)]
    public void Waffle_assigns_every_cell_and_stays_within_one_block_of_exact(long[] values, int cells)
    {
        var counts = WaffleAllocator.Allocate(values, cells);

        Assert.Equal(cells, counts.Sum());
        var total = values.Sum(v => (double)v);
        for (var i = 0; i < values.Length; i++)
        {
            Assert.InRange(counts[i], (values[i] / total * cells) - 1, (values[i] / total * cells) + 1);
        }
    }

    [Fact]
    public void Waffle_with_no_data_assigns_nothing() => Assert.All(WaffleAllocator.Allocate([0, 0], 10), c => Assert.Equal(0, c));

    [Fact]
    public async Task Breakdown_assigns_groups_and_reports_unaccounted_and_free()
    {
        var fs = new FakeFileSystem()
            .AddFile(@"C:\Windows\System32\a.dll", 300)
            .AddFile(@"C:\Users\paulo\AppData\Local\uv\cache\w.whl", 200)
            .AddFile(@"C:\Users\paulo\Documents\cv.pdf", 100)
            .AddFile(@"C:\Users\paulo\VMs\ubuntu.vhdx", 150)
            .AddFile(@"C:\misc\x", 50);
        var env = new FakeEnvironment();
        var scan = await new Scanner(fs, fs, new ManualTimeProvider()).ScanAsync(@"C:\", new ScanOptions(), null, TestContext.Current.CancellationToken);
        var matcher = new RuleMatcher(RuleLoader.LoadEmbedded(), env);

        var slices = UsageBreakdown.Compute(scan, matcher, env, totalBytes: 2000, freeBytes: 1000).ToDictionary(s => s.Group, s => s.Bytes);

        Assert.Equal(300, slices[UsageGroup.System]);
        Assert.Equal(200, slices[UsageGroup.DevCache]);
        Assert.Equal(100, slices[UsageGroup.Personal]);
        Assert.Equal(150, slices[UsageGroup.VirtualMachines]);
        Assert.Equal(50, slices[UsageGroup.Other]);
        Assert.Equal(200, slices[UsageGroup.Unaccounted]);
        Assert.Equal(1000, slices[UsageGroup.Free]);
    }
}

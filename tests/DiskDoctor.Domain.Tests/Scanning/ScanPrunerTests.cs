using DiskDoctor.Domain.Scanning;
using DiskDoctor.Domain.Tests.Support;

namespace DiskDoctor.Domain.Tests.Scanning;

public sealed class ScanPrunerTests
{
    private const long MB = 1024 * 1024;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task<ScanResult> Scan(FakeFileSystem fs, ScanOptions? options = null) =>
        new Scanner(fs, fs, new ManualTimeProvider()).ScanAsync(@"C:\r", options ?? new ScanOptions(), null, Ct);

    private static FakeFileSystem Tree() => new FakeFileSystem()
        .AddFile(@"C:\r\a\big.iso", 300 * MB)
        .AddFile(@"C:\r\a\note.txt", 10)
        .AddFile(@"C:\r\b\c\clip.mp4", 50 * MB)
        .AddFile(@"C:\r\b\x.bin", 5);

    [Fact]
    public async Task Deleted_file_leaves_top_files_large_files_and_every_total()
    {
        var scan = await Scan(Tree());
        var before = scan.Root.ApparentBytes;

        var pruned = ScanPruner.Prune(scan, [new RemovedPath(@"C:\r\a\big.iso")]);

        var a = pruned.Find(@"C:\r\a")!;
        Assert.DoesNotContain(a.TopFiles, f => f.Name == "big.iso");
        Assert.DoesNotContain(pruned.LargeFiles, f => f.Name == "big.iso");
        Assert.Equal(10, a.ApparentBytes);
        Assert.Equal(1, a.FileCount);
        Assert.Equal(before - (300 * MB), pruned.Root.ApparentBytes);
        Assert.Equal(before - (300 * MB), pruned.Root.KindBytes.Sum());
        Assert.Equal(3, pruned.Root.FileCount);
    }

    [Fact]
    public async Task Deleted_folder_leaves_the_tree_and_its_large_files()
    {
        var scan = await Scan(Tree(), new ScanOptions { LargeFileCollectionThreshold = 1 * MB });

        var pruned = ScanPruner.Prune(scan, [new RemovedPath(@"c:\R\B\")]);

        Assert.Null(pruned.Find(@"C:\r\b"));
        Assert.DoesNotContain(pruned.LargeFiles, f => f.Name == "clip.mp4");
        Assert.Equal((300 * MB) + 10, pruned.Root.ApparentBytes);
        Assert.Equal(2, pruned.Root.FileCount);
        Assert.Single(pruned.Root.Children);
    }

    [Fact]
    public async Task Unlisted_file_adjusts_the_aggregate_only_when_its_size_is_known()
    {
        var scan = await Scan(Tree(), new ScanOptions { TopFilesPerDirectory = 0 });
        var a = scan.Find(@"C:\r\a")!;

        Assert.Same(scan, ScanPruner.Prune(scan, [new RemovedPath(@"C:\r\a\note.txt")])); // size unknown: nothing to subtract

        ScanPruner.Prune(scan, [new RemovedPath(@"C:\r\a\note.txt", 10)]);
        Assert.Equal(1, a.OtherFilesCount);
        Assert.Equal(300 * MB, a.ApparentBytes);
    }

    [Fact]
    public async Task Paths_outside_the_scan_the_root_itself_and_unknown_paths_change_nothing()
    {
        var scan = await Scan(Tree());
        var total = scan.Root.ApparentBytes;

        var same = ScanPruner.Prune(scan, [new RemovedPath(@"D:\other"), new RemovedPath(@"C:\r"), new RemovedPath(@"C:\r\zzz")]);

        Assert.Same(scan, same);
        Assert.Equal(total, scan.Root.ApparentBytes);
    }

    [Fact]
    public async Task Readers_keep_a_stable_children_list_while_pruning()
    {
        var scan = await Scan(Tree());
        var snapshot = scan.Root.Children;

        ScanPruner.Prune(scan, [new RemovedPath(@"C:\r\b")]);

        Assert.Equal(2, snapshot.Count); // the list a worker thread was enumerating did not change under it
        Assert.Single(scan.Root.Children);
    }
}

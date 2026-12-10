using DiskDoctor.Domain.FileSystem;
using DiskDoctor.Domain.Scanning;
using DiskDoctor.Domain.Tests.Support;

namespace DiskDoctor.Domain.Tests.Scanning;

public sealed class ScannerTests
{
    private const long MB = 1024 * 1024;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private readonly ManualTimeProvider _time = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Task<ScanResult> Scan(FakeFileSystem fs, string root = @"C:\root", ScanOptions? options = null) =>
        new Scanner(fs, fs, _time).ScanAsync(root, options ?? new ScanOptions { DegreeOfParallelism = 4 }, null, Ct).WaitAsync(Timeout, Ct);

    [Fact]
    public async Task Sums_sizes_and_rolls_up_totals()
    {
        var fs = new FakeFileSystem()
            .AddFile(@"C:\root\a.bin", 10)
            .AddFile(@"C:\root\sub\b.bin", 20)
            .AddFile(@"C:\root\sub\deep\c.bin", 30);

        var result = await Scan(fs);

        Assert.True(result.IsComplete);
        Assert.Equal(60, result.Root.ApparentBytes);
        Assert.Equal(60, result.Root.ReclaimableBytes);
        Assert.Equal(3, result.Root.FileCount);
        var sub = Assert.Single(result.Root.Children);
        Assert.Equal(50, sub.ApparentBytes);
        Assert.Equal(20, sub.OwnApparentBytes);
    }

    [Fact]
    [Trait("Critical", "US-2.2")]
    public async Task Given_junction_to_parent_When_scanning_Then_scan_terminates_and_nothing_is_counted_twice()
    {
        var fs = new FakeFileSystem()
            .AddFile(@"C:\root\a.bin", 100)
            .AddFile(@"C:\root\sub\b.bin", 200)
            .AddJunction(@"C:\root\sub\loop", @"C:\root");
        var baseline = new FakeFileSystem()
            .AddFile(@"C:\root\a.bin", 100)
            .AddFile(@"C:\root\sub\b.bin", 200);

        var result = await Scan(fs);
        var expected = await Scan(baseline);

        Assert.True(result.IsComplete);
        Assert.Equal(expected.Root.ApparentBytes, result.Root.ApparentBytes);
        Assert.Equal(expected.Root.FileCount, result.Root.FileCount);
        Assert.Equal(1, result.Root.LinksSkipped);
        Assert.DoesNotContain(result.Root.Children.Single().Children, c => c.Name == "loop");
    }

    [Fact]
    [Trait("Critical", "US-2.2")]
    public async Task Symlinked_file_is_not_followed_nor_counted()
    {
        var fs = new FakeFileSystem()
            .AddFile(@"C:\big\data.bin", 500)
            .AddFile(@"C:\root\a.bin", 1)
            .AddFileSymlink(@"C:\root\link.bin", @"C:\big\data.bin");

        var result = await Scan(fs);

        Assert.Equal(1, result.Root.ApparentBytes);
        Assert.Equal(1, result.Root.LinksSkipped);
    }

    [Theory]
    [InlineData(FileAttributeBits.Offline)]
    [InlineData(FileAttributeBits.RecallOnDataAccess)]
    [Trait("Story", "US-2.3")]
    public async Task Cloud_only_files_are_skipped_without_opening_them(uint attribute)
    {
        var fs = new FakeFileSystem()
            .AddFile(@"C:\root\local.docx", 10)
            .AddFile(@"C:\root\cloud.mp4", 5_000, attributes: attribute | FileAttributeBits.ReparsePoint, reparseTag: ReparseTags.CloudFiles);

        var result = await Scan(fs);

        Assert.Equal(10, result.Root.ApparentBytes);
        Assert.Equal(1, result.Root.CloudOnlySkipped);
        Assert.Equal(1, fs.IdentityCalls); // the cloud file was never queried/opened
    }

    [Fact]
    [Trait("Story", "US-2.3")]
    public async Task Hydrated_cloud_folder_reparse_point_is_scanned_because_it_is_not_a_name_surrogate()
    {
        var fs = new FakeFileSystem()
            .AddDirectory(@"C:\root\OneDrive", extraAttributes: FileAttributeBits.ReparsePoint, reparseTag: ReparseTags.CloudFiles)
            .AddFile(@"C:\root\OneDrive\kept-local.pdf", 70, attributes: FileAttributeBits.ReparsePoint, reparseTag: ReparseTags.CloudFiles);

        var result = await Scan(fs);

        Assert.Equal(70, result.Root.ApparentBytes);
    }

    [Fact]
    [Trait("Critical", "US-2.4")]
    public async Task Given_file_with_hardlinks_When_computing_reclaimable_Then_it_is_not_counted_as_freeable()
    {
        var fs = new FakeFileSystem()
            .AddFile(@"C:\root\cache\pkg.whl", 1000)
            .AddHardLink(@"C:\venv\Lib\pkg.whl", @"C:\root\cache\pkg.whl") // link lives outside the scanned root
            .AddFile(@"C:\root\cache\own.bin", 10);

        var result = await Scan(fs);

        Assert.Equal(1010, result.Root.ApparentBytes);
        Assert.Equal(10, result.Root.ReclaimableBytes);
        var cache = result.Root.Children.Single();
        Assert.Contains(cache.TopFiles, f => f.Name == "pkg.whl" && f.IsSharedByHardlink);
    }

    [Fact]
    [Trait("Critical", "US-2.4")]
    public async Task Same_physical_file_reached_by_two_paths_inside_root_is_counted_once()
    {
        var fs = new FakeFileSystem()
            .AddFile(@"C:\root\a\model.bin", 4000)
            .AddHardLink(@"C:\root\b\model.bin", @"C:\root\a\model.bin");

        var result = await Scan(fs);

        Assert.Equal(4000, result.TotalApparentBytes);
        Assert.Equal(4000, result.DuplicateHardlinkBytes);
        Assert.Equal(4000, result.Find(@"C:\root\a")!.ApparentBytes); // each folder shows its own content
        Assert.Equal(4000, result.Find(@"C:\root\b")!.ApparentBytes);
        Assert.Equal(0, result.Root.ReclaimableBytes);
        Assert.Equal(2, result.Root.FileCount);
    }

    [Fact]
    public async Task Unknown_identity_is_conservatively_not_reclaimable()
    {
        var fs = new FakeFileSystem().AddFile(@"C:\root\x.bin", 50).FailIdentity(@"C:\root\x.bin");

        var result = await Scan(fs);

        Assert.Equal(50, result.Root.ApparentBytes);
        Assert.Equal(0, result.Root.ReclaimableBytes);
        Assert.Equal(1, result.Root.IdentityUnknownCount);
    }

    [Fact]
    [Trait("Story", "US-2.1")]
    public async Task Keeps_top_N_files_per_directory_and_aggregates_the_rest()
    {
        var fs = new FakeFileSystem();
        for (var i = 1; i <= 10; i++)
        {
            fs.AddFile($@"C:\root\f{i}.bin", i);
        }

        var result = await Scan(fs, options: new ScanOptions { TopFilesPerDirectory = 3, DegreeOfParallelism = 2 });

        Assert.Equal([10L, 9, 8], result.Root.TopFiles.Select(f => f.Size));
        Assert.Equal(7, result.Root.OtherFilesCount);
        Assert.Equal(28, result.Root.OtherFilesBytes);
        Assert.Equal(55, result.Root.ApparentBytes);
    }

    [Fact]
    [Trait("Story", "US-2.1")]
    public async Task Children_are_sorted_by_size_descending_and_findable()
    {
        var fs = new FakeFileSystem()
            .AddFile(@"C:\root\small\a", 1)
            .AddFile(@"C:\root\big\a", 100)
            .AddFile(@"C:\root\mid\a", 10);

        var result = await Scan(fs);

        Assert.Equal(["big", "mid", "small"], result.Root.Children.Select(c => c.Name));
        Assert.Equal(10, result.Find(@"c:\ROOT\mid")!.ApparentBytes);
        Assert.Null(result.Find(@"C:\elsewhere"));
    }

    [Fact]
    [Trait("Story", "US-3.1")]
    public async Task Collects_large_files_sorted_by_size()
    {
        var fs = new FakeFileSystem()
            .AddFile(@"C:\root\a.iso", 300 * MB)
            .AddFile(@"C:\root\x\b.vhdx", 900 * MB)
            .AddFile(@"C:\root\small.txt", 1);

        var result = await Scan(fs);

        Assert.Equal([900 * MB, 300 * MB], result.LargeFiles.Select(f => f.Size));
    }

    [Fact]
    [Trait("Story", "US-2.5")]
    public async Task Access_denied_directory_is_counted_and_scan_continues()
    {
        var fs = new FakeFileSystem()
            .AddFile(@"C:\root\secret\x", 5)
            .AddFile(@"C:\root\open\y", 7)
            .Deny(@"C:\root\secret");

        var result = await Scan(fs);

        Assert.True(result.IsComplete);
        Assert.Equal(7, result.Root.ApparentBytes);
        Assert.Equal(1, result.Root.AccessDeniedCount);
        Assert.True(result.Find(@"C:\root\secret")!.IsAccessDenied);
    }

    [Fact]
    [Trait("Story", "US-2.5")]
    public async Task Cancellation_returns_partial_result_marked_cancelled()
    {
        var fs = new FakeFileSystem().AddFile(@"C:\root\a", 1);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        await cts.CancelAsync();

        var result = await new Scanner(fs, fs, _time).ScanAsync(@"C:\root", new ScanOptions(), null, cts.Token);

        Assert.Equal(ScanStatus.Cancelled, result.Status);
        Assert.False(result.IsComplete);
    }

    [Fact]
    public async Task Rolls_up_most_recent_modification()
    {
        var recent = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        var fs = new FakeFileSystem()
            .AddFile(@"C:\root\old", 1)
            .AddFile(@"C:\root\sub\new", 1, recent);

        var result = await Scan(fs);

        Assert.Equal(recent, result.Root.LastWriteUtc);
    }

    [Fact]
    public async Task Rejects_relative_root()
    {
        var fs = new FakeFileSystem();
        await Assert.ThrowsAsync<ArgumentException>(() => new Scanner(fs, fs, _time).ScanAsync(@"relative\path", new ScanOptions(), null, Ct));
    }
}

[Trait("NFR", "Efficiency")]
public sealed class ScannerEfficiencyTests
{
    /// <summary>Generates a wide tree on the fly (no per-call scans like the general fake), for volume tests.</summary>
    private sealed class SyntheticTree(int dirs, int filesPerDir) : IDirectoryReader, IFileIdentityProvider
    {
        public IEnumerable<FsEntry> Enumerate(string directoryPath)
        {
            if (directoryPath == @"C:\big")
            {
                return Enumerable.Range(0, dirs).Select(d => new FsEntry($"d{d}", FileAttributeBits.Directory, 0, DateTime.UnixEpoch));
            }

            return Enumerable.Range(0, filesPerDir).Select(f => new FsEntry($"f{f}.bin", 0, 1000 + f, DateTime.UnixEpoch));
        }

        public FsEntry? GetEntry(string path) => null;

        public FileIdentity? TryGet(string filePath) => new FileIdentity(1, 1, (UInt128)filePath.GetHashCode());
    }

    [Fact]
    public async Task Kept_file_items_are_bounded_by_top_n_per_directory_and_totals_stay_exact()
    {
        var tree = new SyntheticTree(dirs: 200, filesPerDir: 500); // 100 000 files
        var result = await new Scanner(tree, tree, TimeProvider.System).ScanAsync(@"C:\big", new ScanOptions(), null, TestContext.Current.CancellationToken);

        Assert.Equal(100_000, result.Root.FileCount);
        Assert.Equal(200 * Enumerable.Range(0, 500).Sum(f => 1000L + f), result.Root.ApparentBytes);
        Assert.All(result.Root.Children, c => Assert.Equal(20, c.TopFiles.Count));
        Assert.All(result.Root.Children, c => Assert.Equal(480, c.OtherFilesCount));
        Assert.Equal(1499, result.Root.Children[0].TopFiles[0].Size); // the largest really is first
    }

    [Fact]
    public void File_item_shares_its_directory_path_and_builds_the_full_path_on_demand()
    {
        const string Dir = @"C:\a\b";
        var item = new FileItem(Dir, "x.bin", 1, DateTime.UnixEpoch, 1);

        Assert.Same(Dir, item.DirectoryPath);
        Assert.Equal(@"C:\a\b\x.bin", item.FullPath);
        Assert.Equal("x.bin", item.Name);
    }

    [Fact]
    public void Default_parallelism_is_capped_to_stay_light_on_the_system() =>
        Assert.InRange(new ScanOptions().DegreeOfParallelism, 2, 8);
}

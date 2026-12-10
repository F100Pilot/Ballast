using DiskDoctor.Domain.Scanning;
using DiskDoctor.Domain.Snapshots;
using DiskDoctor.Domain.Tests.Support;

namespace DiskDoctor.Domain.Tests.Snapshots;

public sealed class SnapshotTests
{
    private const long MB = 1024 * 1024;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("Story", "US-4.1")]
    public async Task Builds_folder_sizes_up_to_max_depth_and_large_files()
    {
        var fs = new FakeFileSystem()
            .AddFile(@"C:\r\a\b\c\deep.bin", 10)
            .AddFile(@"C:\r\big.iso", 200 * MB);
        var scan = await new Scanner(fs, fs, new ManualTimeProvider()).ScanAsync(@"C:\r", new ScanOptions(), null, Ct);

        var snapshot = SnapshotBuilder.FromScan(scan, [], "0.1.0", "1.0.0", maxDepth: 2);

        Assert.Equal([@"C:\r", @"C:\r\a", @"C:\r\a\b"], snapshot.Folders.Select(f => f.Path).Order(StringComparer.Ordinal));
        Assert.Equal(200 * MB, Assert.Single(snapshot.LargeFiles).SizeBytes);
        Assert.Equal(200 * MB + 10, snapshot.Header.ApparentBytes);
    }

    [Fact]
    [Trait("Story", "US-2.5")]
    public async Task Cancelled_scan_cannot_become_a_snapshot()
    {
        var fs = new FakeFileSystem().AddFile(@"C:\r\a", 1);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        await cts.CancelAsync();
        var scan = await new Scanner(fs, fs, new ManualTimeProvider()).ScanAsync(@"C:\r", new ScanOptions(), null, cts.Token);

        Assert.Throws<InvalidOperationException>(() => SnapshotBuilder.FromScan(scan, [], "v", "r"));
    }

    private static FolderSize F(string path, long bytes) => new(path, Domain.Common.WinPath.Depth(path) - 1, bytes, bytes, 1);

    [Fact]
    [Trait("Story", "US-4.2")]
    public void Diff_reports_where_growth_concentrates_not_every_ancestor()
    {
        FolderSize[] older = [F(@"C:\r", 100), F(@"C:\r\users", 90), F(@"C:\r\users\p", 90), F(@"C:\r\users\p\uv", 40), F(@"C:\r\users\p\hf", 50), F(@"C:\r\win", 10)];
        FolderSize[] newer = [F(@"C:\r", 160), F(@"C:\r\users", 150), F(@"C:\r\users\p", 150), F(@"C:\r\users\p\uv", 70), F(@"C:\r\users\p\hf", 80), F(@"C:\r\win", 10)];

        var diff = SnapshotDiff.Compare(older, newer, [], []);

        // C:\r and users are explained by a single child; p is where growth splits (uv +30, hf +30).
        Assert.Equal([@"C:\r\users\p", @"C:\r\users\p\hf", @"C:\r\users\p\uv"], diff.TopChanges.Select(d => d.Path));
        Assert.Equal(60, diff.TotalDeltaBytes);
    }

    [Fact]
    [Trait("Story", "US-4.2")]
    public void Diff_marks_new_and_removed_folders_and_new_large_files()
    {
        FolderSize[] older = [F(@"C:\r", 50), F(@"C:\r\gone", 50)];
        FolderSize[] newer = [F(@"C:\r", 70), F(@"C:\r\fresh", 70)];
        LargeFileRecord[] oldLarge = [new(@"C:\r\gone\old.iso", 500 * MB, DateTime.UnixEpoch, 1)];
        LargeFileRecord[] newLarge = [new(@"C:\r\fresh\model.gguf", 900 * MB, DateTime.UnixEpoch, 1)];

        var diff = SnapshotDiff.Compare(older, newer, oldLarge, newLarge);

        Assert.Contains(diff.TopChanges, d => d.Path == @"C:\r\fresh" && d.Kind == ChangeKind.New && d.DeltaBytes == 70);
        Assert.Contains(diff.TopChanges, d => d.Path == @"C:\r\gone" && d.Kind == ChangeKind.Removed && d.DeltaBytes == -50);
        Assert.Equal(@"C:\r\fresh\model.gguf", Assert.Single(diff.NewLargeFiles).Path);
    }

    [Fact]
    public void Diff_respects_top_limit_and_ignores_unchanged()
    {
        var older = Enumerable.Range(0, 30).Select(i => F($@"C:\r\d{i}", 10)).Append(F(@"C:\r", 300)).ToList();
        var newer = Enumerable.Range(0, 30).Select(i => F($@"C:\r\d{i}", 10 + i)).Append(F(@"C:\r", 735)).ToList();

        var diff = SnapshotDiff.Compare(older, newer, [], [], top: 5);

        Assert.Equal(5, diff.TopChanges.Count);
        Assert.DoesNotContain(diff.TopChanges, d => d.Path == @"C:\r\d0");
        Assert.Equal(29, diff.TopChanges[1].DeltaBytes);
    }
}

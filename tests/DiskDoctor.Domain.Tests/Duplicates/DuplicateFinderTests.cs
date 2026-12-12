using DiskDoctor.Domain.Duplicates;
using DiskDoctor.Domain.FileSystem;
using DiskDoctor.Domain.Tests.Support;

namespace DiskDoctor.Domain.Tests.Duplicates;

public sealed class DuplicateFinderTests
{
    private const long MB = 1024 * 1024;

    /// <summary>Content per path; partial hash sees only the first character (same start, different end → partial match).</summary>
    private sealed class FakeHasher(Dictionary<string, string> content) : IFileHasher
    {
        public List<(string Path, HashScope Scope)> Calls { get; } = [];

        public string? Hash(string path, HashScope scope, CancellationToken cancellationToken)
        {
            Calls.Add((path, scope));
            return content.TryGetValue(path, out var c) ? (scope == HashScope.Partial ? c[..1] : c) : null;
        }
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Groups_identical_files_and_reports_the_wasted_space()
    {
        var fs = new FakeFileSystem()
            .AddFile(@"C:\r\a\video.mp4", 50 * MB, new DateTime(2024, 1, 1))
            .AddFile(@"C:\r\b\video (1).mp4", 50 * MB, new DateTime(2025, 1, 1))
            .AddFile(@"C:\r\c\video-copy.mp4", 50 * MB, new DateTime(2023, 1, 1))
            .AddFile(@"C:\r\other.bin", 50 * MB) // same size, different content
            .AddFile(@"C:\r\unique.iso", 70 * MB);
        var hasher = new FakeHasher(new()
        {
            [@"C:\r\a\video.mp4"] = "AAA",
            [@"C:\r\b\video (1).mp4"] = "AAA",
            [@"C:\r\c\video-copy.mp4"] = "AAA",
            [@"C:\r\other.bin"] = "AXX", // passes the partial hash, fails the full one
            [@"C:\r\unique.iso"] = "U",
        });
        var progress = new DuplicateProgress();

        var groups = new DuplicateFinder(fs, fs, hasher).Find(@"C:\r", DuplicateFinder.DefaultMinimumBytes, progress, Ct);

        var g = Assert.Single(groups);
        Assert.Equal(3, g.Files.Count);
        Assert.Equal(100 * MB, g.WastedBytes);
        Assert.Equal(@"C:\r\c\video-copy.mp4", g.Files[0].Path); // oldest first: the likely original
        Assert.DoesNotContain(hasher.Calls, c => c.Path.EndsWith("unique.iso", StringComparison.Ordinal)); // unique size: never read
        Assert.Equal(5, progress.FilesSeen);
    }

    [Fact]
    public void Hardlinks_links_cloud_only_and_small_files_are_never_copies()
    {
        var fs = new FakeFileSystem()
            .AddFile(@"C:\r\venv1\lib.dll", 5 * MB)
            .AddHardLink(@"C:\r\venv2\lib.dll", @"C:\r\venv1\lib.dll")
            .AddFile(@"C:\r\cloud\a.bin", 5 * MB, attributes: FileAttributeBits.RecallOnDataAccess)
            .AddFile(@"C:\r\local\a.bin", 5 * MB)
            .AddFile(@"C:\r\s1.txt", 10)
            .AddFile(@"C:\r\s2.txt", 10)
            .AddJunction(@"C:\r\loop", @"C:\r");
        var hasher = new FakeHasher(new()
        {
            [@"C:\r\venv1\lib.dll"] = "L",
            [@"C:\r\venv2\lib.dll"] = "L",
            [@"C:\r\cloud\a.bin"] = "Z",
            [@"C:\r\local\a.bin"] = "Z",
            [@"C:\r\s1.txt"] = "S",
            [@"C:\r\s2.txt"] = "S",
        });

        var groups = new DuplicateFinder(fs, fs, hasher).Find(@"C:\r", DuplicateFinder.DefaultMinimumBytes, null, Ct);

        Assert.Empty(groups);
        Assert.DoesNotContain(hasher.Calls, c => c.Path.Contains("cloud", StringComparison.Ordinal));
    }

    [Fact]
    public void Unreadable_files_drop_out_and_cancellation_stops()
    {
        var fs = new FakeFileSystem().AddFile(@"C:\r\x.bin", 2 * MB).AddFile(@"C:\r\y.bin", 2 * MB);
        var finder = new DuplicateFinder(fs, fs, new FakeHasher(new() { [@"C:\r\x.bin"] = "Q" }));

        Assert.Empty(finder.Find(@"C:\r", DuplicateFinder.DefaultMinimumBytes, null, Ct));
        Assert.Throws<OperationCanceledException>(() => finder.Find(@"C:\r", 1, null, new CancellationToken(canceled: true)));
    }
}

using DiskDoctor.Domain.Rules;
using DiskDoctor.Domain.Scanning;
using DiskDoctor.Domain.Suggestions;
using DiskDoctor.Domain.Tests.Support;

namespace DiskDoctor.Domain.Tests.Suggestions;

public sealed class ExtractedArchivesTests
{
    private const long MB = 1024 * 1024;

    private sealed class FakeLister(Dictionary<string, IReadOnlyList<ArchiveEntry>?> listings) : IArchiveLister
    {
        public int Calls { get; private set; }

        public bool Supports(string fileName) => fileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || fileName.EndsWith(".7z", StringComparison.OrdinalIgnoreCase);

        public IReadOnlyList<ArchiveEntry>? List(string archivePath, CancellationToken cancellationToken)
        {
            Calls++;
            return listings.TryGetValue(archivePath, out var l) ? l : null;
        }
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static FakeFileSystem Disk() => new FakeFileSystem()
        .AddFile(@"C:\d\Proj.zip", 40 * MB)
        .AddFile(@"C:\d\Proj\readme.txt", 10)
        .AddFile(@"C:\d\Proj\src\main.c", 30 * MB);

    private static Task<ScanResult> Scan(FakeFileSystem fs) =>
        new Scanner(fs, fs, new ManualTimeProvider()).ScanAsync(@"C:\d", new ScanOptions(), null, Ct);

    private static readonly IReadOnlyList<ArchiveEntry> ProjEntries =
        [new(@"readme.txt", 10, false), new(@"src", 0, true), new(@"src\main.c", 30 * MB, false)];

    [Fact]
    [Trait("Story", "US-5.3")]
    public async Task Archive_fully_present_in_the_sibling_folder_is_marked_review()
    {
        var fs = Disk();
        var detector = new ExtractedArchiveDetector(new FakeLister(new() { [@"C:\d\Proj.zip"] = ProjEntries }), fs);

        var found = detector.Find(await Scan(fs), Ct);

        var archive = Assert.Single(found);
        Assert.Equal(@"C:\d\Proj.zip", archive.FullPath);
        var suggestion = ExtractedArchiveDetector.ToSuggestion(found)!;
        Assert.Equal(Classification.Review, suggestion.Rule.Classification);
        Assert.True(suggestion.Rule.LiteralPaths);
        Assert.False(suggestion.Rule.IsManual); // nothing starts selected
        Assert.Equal(40 * MB, suggestion.EstimatedApparentBytes);
    }

    [Fact]
    [Trait("Story", "US-5.3")]
    public async Task Archive_with_single_top_folder_extracted_next_to_it_is_marked()
    {
        var fs = Disk();
        IReadOnlyList<ArchiveEntry> entries = [new(@"Proj\readme.txt", 10, false), new(@"Proj\src\main.c", 30 * MB, false)];
        var detector = new ExtractedArchiveDetector(new FakeLister(new() { [@"C:\d\Proj.zip"] = entries }), fs);

        Assert.Single(detector.Find(await Scan(fs), Ct));
    }

    [Theory]
    [InlineData("readme.txt", 11)] // size differs
    [InlineData("missing.txt", 10)] // entry missing on disk
    [InlineData(@"..\escape.txt", 10)] // zip-slip path
    [Trait("Story", "US-5.3")]
    public async Task Any_mismatch_means_not_marked(string extraPath, long size)
    {
        var fs = Disk();
        IReadOnlyList<ArchiveEntry> entries = [.. ProjEntries.Where(e => e.RelativePath != "readme.txt"), new(extraPath, size, false)];
        var detector = new ExtractedArchiveDetector(new FakeLister(new() { [@"C:\d\Proj.zip"] = entries }), fs);

        Assert.Empty(detector.Find(await Scan(fs), Ct));
    }

    [Fact]
    public async Task Unreadable_small_or_folderless_archives_are_ignored_and_results_are_cached()
    {
        var fs = Disk().AddFile(@"C:\d\Lone.zip", 50 * MB).AddFile(@"C:\d\Tiny.zip", 1 * MB).AddDirectory(@"C:\d\Tiny");
        var lister = new FakeLister(new() { [@"C:\d\Proj.zip"] = null });
        var detector = new ExtractedArchiveDetector(lister, fs);
        var scan = await Scan(fs);

        Assert.Empty(detector.Find(scan, Ct));
        Assert.Empty(detector.Find(scan, Ct));
        Assert.Equal(1, lister.Calls); // Lone has no folder, Tiny is too small, Proj is listed once
        Assert.Null(ExtractedArchiveDetector.ToSuggestion([]));
    }

    [Fact]
    [Trait("Story", "US-5.3")]
    public void Parses_7z_technical_listing()
    {
        const string text = "Path = Proj/readme.txt\r\nSize = 10\r\nAttributes = A\r\n\r\nPath = Proj/src\r\nSize = 0\r\nAttributes = D\r\n\r\nPath = Proj/src/main.c\r\nSize = 31457280\r\nFolder = -\r\n";

        var entries = SevenZipListing.Parse(text)!;

        Assert.Equal(3, entries.Count);
        Assert.Equal(new ArchiveEntry(@"Proj\readme.txt", 10, false), entries[0]);
        Assert.True(entries[1].IsDirectory);
        Assert.Equal(31457280, entries[2].Size);
        Assert.Null(SevenZipListing.Parse(""));
        Assert.Null(SevenZipListing.Parse("ERROR: Can not open the file as archive"));
    }
}

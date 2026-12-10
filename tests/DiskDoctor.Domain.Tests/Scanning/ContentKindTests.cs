using DiskDoctor.Domain.Scanning;
using DiskDoctor.Domain.Tests.Support;

namespace DiskDoctor.Domain.Tests.Scanning;

public sealed class ContentKindTests
{
    [Theory]
    [InlineData("filme.MKV", ContentKind.Video)]
    [InlineData("foto.jpeg", ContentKind.Image)]
    [InlineData("musica.flac", ContentKind.Audio)]
    [InlineData("backup.tar.gz", ContentKind.Archive)]
    [InlineData("setup.exe", ContentKind.Programs)]
    [InlineData("scenery.bgl", ContentKind.Games)]
    [InlineData("model.safetensors", ContentKind.Code)]
    [InlineData("fatura.pdf", ContentKind.Documents)]
    [InlineData("docker_data.vhdx", ContentKind.VirtualDisks)]
    [InlineData("README", ContentKind.Other)]
    [InlineData("weird.", ContentKind.Other)]
    [InlineData(".gitignore", ContentKind.Other)]
    public void Classifies_by_extension_case_insensitively(string name, ContentKind expected) =>
        Assert.Equal(expected, ContentKinds.Classify(name));

    [Fact]
    public void Dominant_kind_is_the_one_with_most_bytes()
    {
        var bytes = new long[ContentKinds.Count];
        bytes[(int)ContentKind.Audio] = 10;
        bytes[(int)ContentKind.Video] = 30;

        Assert.Equal(ContentKind.Video, ContentKinds.Dominant(bytes));
        Assert.Equal(ContentKind.Other, ContentKinds.Dominant(new long[ContentKinds.Count]));
    }

    [Fact]
    public async Task Scanner_sums_bytes_per_kind_and_rolls_them_up()
    {
        var fs = new FakeFileSystem()
            .AddFile(@"C:\m\Video\a.mp4", 700)
            .AddFile(@"C:\m\Video\b.srt", 1)
            .AddFile(@"C:\m\Musica\c.mp3", 200)
            .AddFile(@"C:\m\Musica\capa.jpg", 50);

        var result = await new Scanner(fs, fs, new ManualTimeProvider()).ScanAsync(@"C:\m", new ScanOptions(), null, TestContext.Current.CancellationToken);

        Assert.Equal(700, result.Root.KindBytes[(int)ContentKind.Video]);
        Assert.Equal(200, result.Root.KindBytes[(int)ContentKind.Audio]);
        Assert.Equal(50, result.Root.KindBytes[(int)ContentKind.Image]);
        Assert.Equal(1, result.Root.KindBytes[(int)ContentKind.Other]);
        Assert.Equal(ContentKind.Video, result.Root.DominantKind);
        Assert.Equal(ContentKind.Audio, result.Find(@"C:\m\Musica")!.DominantKind);
        Assert.Equal(result.Root.ApparentBytes, result.Root.KindBytes.Sum());
    }
}

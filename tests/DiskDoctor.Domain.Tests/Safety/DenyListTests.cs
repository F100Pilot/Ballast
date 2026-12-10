using DiskDoctor.Domain.Common;
using DiskDoctor.Domain.Safety;
using DiskDoctor.Domain.Tests.Support;

namespace DiskDoctor.Domain.Tests.Safety;

public sealed class DenyListTests
{
    private readonly DenyList _deny = DenyList.CreateDefault(new FakeEnvironment(), @"C:\Users\paulo\AppData\Local\DiskDoctor");

    [Theory]
    [InlineData(@"C:\Windows")]
    [InlineData(@"C:\Windows\WinSxS\x86_foo")]
    [InlineData(@"c:\windows\system32\..\System32\drivers")]
    [InlineData(@"\\?\C:\Windows\Temp")]
    [InlineData(@"C:\Windows.\Temp")]
    [InlineData(@"C:/Program Files/App")]
    [InlineData(@"C:\Program Files (x86)")]
    [InlineData(@"C:\")]
    [InlineData(@"D:\")]
    [InlineData(@"D:\pagefile.sys")]
    [InlineData(@"C:\hiberfil.sys")]
    [InlineData(@"C:\Users")]
    [InlineData(@"C:\Users\paulo")]
    [InlineData(@"C:\Users\paulo\Documents")]
    [InlineData(@"C:\Users\paulo\AppData\Local")]
    [InlineData(@"C:\ProgramData")]
    [InlineData(@"C:\ProgramData\Microsoft")]
    [InlineData(@"C:\ProgramData\Microsoft\Windows\Start Menu")]
    [InlineData(@"C:\Users\paulo\AppData\Local\DiskDoctor\diskdoctor.db")]
    [InlineData(@"C:\$Recycle.Bin\S-1-5")]
    [InlineData(@"C:\System Volume Information")]
    [InlineData(@"C:\PROGRA~1\App")]
    [InlineData(@"relative\path")]
    [InlineData(@"C:\..")]
    [InlineData("")]
    [Trait("Critical", "US-6.5")]
    public void Denies_protected_paths_and_every_spelling_of_them(string path)
    {
        var decision = _deny.Check(path);

        Assert.True(decision.IsDenied, $"{path} should be denied");
        Assert.False(string.IsNullOrEmpty(decision.Reason));
    }

    [Theory]
    [InlineData(@"C:\Users\paulo\AppData\Local\uv\cache")]
    [InlineData(@"C:\Users\paulo\AppData\Local\Temp\setup123")]
    [InlineData(@"C:\Users\paulo\Downloads\old.zip")]
    [InlineData(@"C:\ProgramData\Microsoft\WDF\abc.hdmp")]
    [InlineData(@"D:\data\scratch")]
    public void Allows_cleanable_locations(string path) => Assert.False(_deny.Check(path).IsDenied, path);

    [Fact]
    [Trait("Critical", "US-6.5")]
    public void Ancestor_of_a_protected_path_is_denied_even_if_not_listed()
    {
        // Deleting C:\Users\paulo\AppData would delete AppData\Local (Node) → denied.
        Assert.True(_deny.Check(@"C:\Users\paulo\AppData").IsDenied);
    }

    [Fact]
    [Trait("Critical", "US-6.5")]
    public void Denied_if_any_spelling_is_protected()
    {
        // Requested path looks harmless but resolves (junction) into Windows.
        Assert.True(_deny.Check(@"D:\innocent\link", @"C:\Windows\System32").IsDenied);
    }

    [Fact]
    public void Entries_are_normalized()
    {
        Assert.All(_deny.Entries, e => Assert.Equal(WinPath.Normalize(e.Path), e.Path));
        Assert.True(_deny.Check([]).IsDenied);
    }
}

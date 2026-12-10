using DiskDoctor.Domain.Scanning;

namespace DiskDoctor.Domain.Tests;

public sealed class ArchitectureTests
{
    [Fact]
    [Trait("NFR", "NFR-3")]
    public void Domain_has_no_network_windows_or_persistence_dependencies()
    {
        var references = typeof(Scanner).Assembly.GetReferencedAssemblies().Select(a => a.Name!).ToList();

        Assert.DoesNotContain(references, r => r.StartsWith("System.Net.Http", StringComparison.Ordinal) || r.StartsWith("System.Net.Sockets", StringComparison.Ordinal));
        Assert.DoesNotContain(references, r => r.Contains("Windows", StringComparison.OrdinalIgnoreCase) || r.Contains("Win32", StringComparison.Ordinal));
        Assert.DoesNotContain(references, r => r.Contains("Sqlite", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(references, r => r.StartsWith("DiskDoctor.", StringComparison.Ordinal));
    }
}

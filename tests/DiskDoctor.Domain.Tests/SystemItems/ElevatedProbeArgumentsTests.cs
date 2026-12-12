using DiskDoctor.Domain.SystemItems;

namespace DiskDoctor.Domain.Tests.SystemItems;

/// <summary>Threat T1: the elevated helper accepts exactly one well-formed pipe name and nothing else.</summary>
public sealed class ElevatedProbeArgumentsTests
{
    [Fact]
    [Trait("Threat", "T1")]
    public void Accepts_only_the_switch_and_a_generated_pipe_name()
    {
        var name = ElevatedProbeArguments.NewPipeName();

        Assert.True(ElevatedProbeArguments.TryParse(["--elevated-probe", name], out var parsed));
        Assert.Equal(name, parsed);
    }

    [Theory]
    [InlineData]
    [InlineData("--elevated-probe")]
    [InlineData("--elevated-probe", "DiskDoctor-probe-0123456789abcdef0123456789abcdef", "--extra")]
    [InlineData("--elevated-probe", "DiskDoctor-probe-0123")]
    [InlineData("--elevated-probe", "DiskDoctor-probe-0123456789ABCDEF0123456789ABCDEF")]
    [InlineData("--elevated-probe", @"\\.\pipe\DiskDoctor-probe-0123456789abcdef0123456789abcdef")]
    [InlineData("--elevated-probe", "DiskDoctor-probe-0123456789abcdef0123456789abcdef & calc")]
    [InlineData("--ELEVATED-PROBE", "DiskDoctor-probe-0123456789abcdef0123456789abcdef")]
    [InlineData("--scan", "DiskDoctor-probe-0123456789abcdef0123456789abcdef")]
    [Trait("Threat", "T1")]
    public void Rejects_anything_else(params string[] args) => Assert.False(ElevatedProbeArguments.TryParse(args, out _));

    [Fact]
    [Trait("Threat", "T1")]
    public void Commands_are_fixed_absolute_and_measure_only()
    {
        var commands = ProbeCommand.All(@"C:\Windows");

        Assert.Equal(2, commands.Count);
        Assert.All(commands, c => Assert.StartsWith(@"C:\Windows\System32\", c.Executable, StringComparison.Ordinal));
        Assert.Equal(["list", "shadowstorage"], commands[0].Arguments);
        Assert.Equal(["/Online", "/Cleanup-Image", "/AnalyzeComponentStore"], commands[1].Arguments);
        Assert.DoesNotContain(commands.SelectMany(c => c.Arguments), a => a.Contains("delete", StringComparison.OrdinalIgnoreCase) || a.Contains("StartComponentCleanup", StringComparison.OrdinalIgnoreCase));
    }
}

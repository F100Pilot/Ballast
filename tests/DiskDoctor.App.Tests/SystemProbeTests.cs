using DiskDoctor.App.Services;
using DiskDoctor.App.ViewModels;
using DiskDoctor.Domain.SystemItems;

namespace DiskDoctor.App.Tests;

public sealed class SystemProbeTests
{
    private sealed class FixedProbe(SystemProbeResult result) : ISystemProbe
    {
        public Task<SystemProbeResult> RunAsync(CancellationToken cancellationToken) => Task.FromResult(result);
    }

    [Fact]
    [Trait("Story", "US-8.1")]
    public Task Measures_restore_points_and_winsxs_and_only_advises() => UiThread.RunAsync(async () =>
    {
        var main = new MainViewModel(new DiskDoctorService(DemoBackend.Create()));
        Assert.True(main.System.ProbeCommand.CanExecute(null));

        await main.System.ProbeAsync();

        Assert.Contains(main.System.ProbeFigures, f => f.Title == "Pontos de restauro C:");
        Assert.Contains(main.System.ProbeFigures, f => f.Title == "WinSxS recuperável");
        Assert.Contains("StartComponentCleanup", main.System.ProbeAdvice, StringComparison.Ordinal);
        Assert.Contains("não aplica", main.System.ProbeAdvice, StringComparison.Ordinal);
        Assert.Contains("vssadmin.shadowstorage", main.System.RawOutput, StringComparison.Ordinal);
        Assert.False(main.System.IsProbing);
    });

    [Fact]
    [Trait("Story", "US-8.1")]
    public Task Declined_uac_shows_not_analysed() => UiThread.RunAsync(async () =>
    {
        var vm = new SystemViewModel(new SessionState(), new FixedProbe(new SystemProbeResult(ProbeStatus.Declined, [])));

        await vm.ProbeAsync();

        Assert.Equal("Não analisado (elevação recusada).", vm.ProbeStatus);
        Assert.Empty(vm.ProbeFigures);
    });

    [Fact]
    public Task Unrecognised_output_points_to_the_raw_text() => UiThread.RunAsync(async () =>
    {
        var vm = new SystemViewModel(new SessionState(), new FixedProbe(new SystemProbeResult(ProbeStatus.Completed,
            [new ProbeOutput(ProbeCommand.ComponentStoreId, 740, "Error: 740", string.Empty, false)])));

        await vm.ProbeAsync();

        Assert.StartsWith("Resultado não reconhecido", vm.ProbeStatus, StringComparison.Ordinal);
        Assert.Contains("Error: 740", vm.RawOutput, StringComparison.Ordinal);
    });
}

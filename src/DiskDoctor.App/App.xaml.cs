using System.IO;
using System.Windows;
using System.Windows.Threading;

using DiskDoctor.App.Services;
using DiskDoctor.App.ViewModels;
using DiskDoctor.App.Views;
using DiskDoctor.Domain.Scanning;

namespace DiskDoctor.App;

// The view model is disposed in OnExit; Application has no IDisposable lifecycle.
#pragma warning disable CA1001
public partial class App : Application
#pragma warning restore CA1001
{
    private MainViewModel? _main;
    private Mutex? _singleInstance;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var args = e.Args;

        // Elevated helper (ADR-0007): no window, no data folder, no rules; runs the fixed probe and exits.
        if (DiskDoctor.Domain.SystemItems.ElevatedProbeArguments.IsProbeInvocation(args))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Shutdown(DiskDoctor.Infrastructure.Windows.ElevatedProbeHost.Run(args));
            return;
        }

        if (args.Contains("--headless", StringComparer.OrdinalIgnoreCase))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Shutdown(await RunHeadlessAsync(args).ConfigureAwait(true));
            return;
        }

        // One interactive instance per user session: two UIs scanning at once would only compete for the disk.
        _singleInstance = new Mutex(initiallyOwned: true, @"Local\DiskDoctor.App", out var isFirst);
        if (!isFirst)
        {
            MessageBox.Show("O DiskDoctor já está aberto.", "DiskDoctor", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown(0);
            return;
        }

        DispatcherUnhandledException += OnUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, ev) => ErrorLog.Write(ev.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, ev) =>
        {
            ErrorLog.Write(ev.Exception);
            ev.SetObserved();
        };
        var backend = args.Contains("--demo", StringComparer.OrdinalIgnoreCase) ? DemoBackend.Create() : RealBackend.Create();
        _main = new MainViewModel(new DiskDoctorService(backend));
        var window = new MainWindow { DataContext = _main };
        MainWindow = window;
        window.Show();
        _main.StartLiveUpdates();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _main?.Dispose();
        _singleInstance?.Dispose();
        base.OnExit(e);
    }

    /// <summary>Scheduled weekly scan (US-4.4): scans and stores a snapshot, never cleans anything.</summary>
    private static async Task<int> RunHeadlessAsync(string[] args)
    {
        var index = Array.FindIndex(args, a => a.Equals("--scan", StringComparison.OrdinalIgnoreCase));
        var root = index >= 0 && index + 1 < args.Length ? args[index + 1] : @"C:\";

        // --benchmark: full speed (no background mode) so perf.jsonl measures NFR-2; otherwise low CPU and I/O priority.
        var benchmark = args.Contains("--benchmark", StringComparer.OrdinalIgnoreCase);
        if (!benchmark)
        {
            DiskDoctor.Infrastructure.Windows.BackgroundMode.TryEnter();
        }

        try
        {
            var service = new DiskDoctorService(RealBackend.Create());
            var progress = new ScanProgress();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var result = await service.ScanAsync(root, progress, CancellationToken.None).ConfigureAwait(false);
            service.RecordMetrics(result, progress, clock.Elapsed);
            if (!result.IsComplete)
            {
                return 2;
            }

            service.SaveSnapshot(result);
            return 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            ErrorLog.Write(ex);
            return 1;
        }
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        ErrorLog.Write(e.Exception);
        MessageBox.Show(
            MainWindow,
            "Ocorreu um erro inesperado. Nenhuma operação de limpeza ficou a meio sem registo.\n\n" + e.Exception.Message,
            "DiskDoctor",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }
}

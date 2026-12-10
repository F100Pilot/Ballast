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

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var args = e.Args;
        if (args.Contains("--headless", StringComparer.OrdinalIgnoreCase))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Shutdown(await RunHeadlessAsync(args).ConfigureAwait(true));
            return;
        }

        DispatcherUnhandledException += OnUnhandledException;
        var backend = args.Contains("--demo", StringComparer.OrdinalIgnoreCase) ? DemoBackend.Create() : RealBackend.Create();
        _main = new MainViewModel(new DiskDoctorService(backend));
        var window = new MainWindow { DataContext = _main };
        MainWindow = window;
        window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _main?.Dispose();
        base.OnExit(e);
    }

    /// <summary>Scheduled weekly scan (US-4.4): scans and stores a snapshot, never cleans anything.</summary>
    private static async Task<int> RunHeadlessAsync(string[] args)
    {
        var index = Array.FindIndex(args, a => a.Equals("--scan", StringComparison.OrdinalIgnoreCase));
        var root = index >= 0 && index + 1 < args.Length ? args[index + 1] : @"C:\";
        try
        {
            var service = new DiskDoctorService(RealBackend.Create());
            var result = await service.ScanAsync(root, new ScanProgress(), CancellationToken.None).ConfigureAwait(false);
            if (!result.IsComplete)
            {
                return 2;
            }

            service.SaveSnapshot(result);
            return 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            return 1;
        }
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show(
            MainWindow,
            "Ocorreu um erro inesperado. Nenhuma operação de limpeza ficou a meio sem registo.\n\n" + e.Exception.Message,
            "DiskDoctor",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }
}

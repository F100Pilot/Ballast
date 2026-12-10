using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;

namespace DiskDoctor.App.Tests;

/// <summary>
/// One STA thread with a running Dispatcher and the app's resources loaded, shared by all UI tests.
/// Also collects WPF binding errors so a broken XAML binding fails the tests.
/// </summary>
internal static class UiThread
{
    private static readonly Lazy<Dispatcher> Instance = new(Start);

    public static List<string> BindingErrors { get; } = [];

    public static Task RunAsync(Func<Task> work)
    {
        var tcs = new TaskCompletionSource();
        Instance.Value.InvokeAsync(async () =>
        {
            try
            {
                await work().ConfigureAwait(true);
                tcs.SetResult();
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        });
        return tcs.Task;
    }

    private static Dispatcher Start()
    {
        Dispatcher? dispatcher = null;
        using var ready = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            dispatcher = Dispatcher.CurrentDispatcher;
            DiskDoctor.App.Effects.Motion.ForcedOff = true; // deterministic frames for screenshots
            var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.InitializeComponent();
            PresentationTraceSources.Refresh();
            PresentationTraceSources.DataBindingSource.Listeners.Add(new BindingErrorListener());
            PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
            ready.Set();
            Dispatcher.Run();
        })
        {
            IsBackground = true,
            Name = "UI tests",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
        return dispatcher!;
    }

    private sealed class BindingErrorListener : TraceListener
    {
        public override void Write(string? message)
        {
        }

        public override void WriteLine(string? message)
        {
            if (message is not null)
            {
                lock (BindingErrors)
                {
                    BindingErrors.Add(message);
                }
            }
        }
    }
}

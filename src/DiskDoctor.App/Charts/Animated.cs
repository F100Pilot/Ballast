using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;

using DiskDoctor.App.Effects;

namespace DiskDoctor.App.Charts;

/// <summary>
/// Base for decorative elements that redraw over time. Light on the system: ~24 fps, and only while the
/// element is visible, its window is active and not minimised, and motion is allowed.
/// </summary>
public abstract class AnimatedElement : FrameworkElement
{
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(42) };
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private Window? _window;

    protected AnimatedElement()
    {
        _timer.Tick += (_, _) => InvalidateVisual();
        Loaded += (_, _) => Attach();
        Unloaded += (_, _) => Detach();
        IsVisibleChanged += (_, _) => UpdateTimer();
    }

    /// <summary>Seconds of animation time; frozen at a fixed instant when motion is off (deterministic screenshots).</summary>
    protected double Time => Motion.Enabled ? _clock.Elapsed.TotalSeconds : 4.0;

    private void Attach()
    {
        _window = Window.GetWindow(this);
        if (_window is not null)
        {
            _window.Activated += OnWindowChanged;
            _window.Deactivated += OnWindowChanged;
            _window.StateChanged += OnWindowChanged;
        }

        UpdateTimer();
    }

    private void Detach()
    {
        _timer.Stop();
        if (_window is not null)
        {
            _window.Activated -= OnWindowChanged;
            _window.Deactivated -= OnWindowChanged;
            _window.StateChanged -= OnWindowChanged;
            _window = null;
        }
    }

    private void OnWindowChanged(object? sender, EventArgs e) => UpdateTimer();

    private void UpdateTimer()
    {
        var windowActive = _window is null || (_window.IsActive && _window.WindowState != WindowState.Minimized);
        if (Motion.Enabled && IsVisible && IsLoaded && windowActive)
        {
            _clock.Start();
            _timer.Start();
        }
        else
        {
            _clock.Stop(); // resume where it paused, no jump
            _timer.Stop();
        }
    }
}

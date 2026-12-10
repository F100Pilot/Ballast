using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;

using DiskDoctor.App.Effects;

namespace DiskDoctor.App.Charts;

/// <summary>Base for decorative elements that redraw over time (~30 fps) only while visible and motion is allowed.</summary>
public abstract class AnimatedElement : FrameworkElement
{
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    protected AnimatedElement()
    {
        _timer.Tick += (_, _) => InvalidateVisual();
        Loaded += (_, _) => UpdateTimer();
        Unloaded += (_, _) => _timer.Stop();
        IsVisibleChanged += (_, _) => UpdateTimer();
    }

    /// <summary>Seconds since creation; frozen at a fixed instant when motion is off (deterministic screenshots).</summary>
    protected double Time => Motion.Enabled ? _clock.Elapsed.TotalSeconds : 4.0;

    private void UpdateTimer()
    {
        if (Motion.Enabled && IsVisible && IsLoaded)
        {
            _timer.Start();
        }
        else
        {
            _timer.Stop();
        }
    }
}

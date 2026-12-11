using System.Collections.Concurrent;
using System.IO;
using System.Windows;
using System.Windows.Threading;

using DiskDoctor.Domain.Common;
using DiskDoctor.Domain.FileSystem;
using DiskDoctor.Domain.Scanning;

namespace DiskDoctor.App.Services;

/// <summary>
/// Polls drive capacity so free/used figures follow the disk in real time. Each poll is a handful of
/// GetDiskFreeSpaceEx calls on a worker thread; it is skipped while the window is minimised or a poll is still running
/// (a slow network or optical drive never stacks up work), and listeners are called only when something changed.
/// </summary>
public sealed class DriveMonitor : IDisposable
{
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromSeconds(2);

    private readonly Func<IReadOnlyList<DriveStatus>> _read;
    private readonly DispatcherTimer _timer;
    private IReadOnlyList<DriveStatus> _last = [];
    private bool _polling;

    public DriveMonitor(Func<IReadOnlyList<DriveStatus>> read, TimeSpan? interval = null)
    {
        _read = read;
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = interval ?? DefaultInterval };
        _timer.Tick += async (_, _) => await PollAsync().ConfigureAwait(true);
    }

    public event EventHandler<IReadOnlyList<DriveStatus>>? Changed;

    public void Start(IReadOnlyList<DriveStatus> current)
    {
        _last = current;
        _timer.Start();
    }

    public async Task PollAsync()
    {
        if (_polling || Application.Current?.MainWindow?.WindowState == WindowState.Minimized)
        {
            return;
        }

        _polling = true;
        try
        {
            var drives = await Task.Run(_read).ConfigureAwait(true);
            if (!drives.SequenceEqual(_last))
            {
                _last = drives;
                Changed?.Invoke(this, drives);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A drive vanished mid-read: the next poll sees the new state.
        }
        finally
        {
            _polling = false;
        }
    }

    public void Dispose() => _timer.Stop();
}

/// <summary>
/// Watches the analysed folder for deletions made by any program (Explorer, a shell, DiskDoctor itself) and reports
/// them in batches on the UI thread, so deleted items stop appearing everywhere without a new scan.
/// Only names are watched (no content, no attributes); a buffer overflow just means some deletions wait for the next scan.
/// </summary>
public sealed class DeletionWatcher : IDisposable
{
    private readonly Func<IReadOnlyCollection<RemovedPath>, Task> _apply;
    private readonly ConcurrentQueue<string> _pending = new();
    private readonly DispatcherTimer _flush;
    private FileSystemWatcher? _watcher;
    private string? _root;

    public DeletionWatcher(Func<IReadOnlyCollection<RemovedPath>, Task> apply)
    {
        _apply = apply;
        _flush = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _flush.Tick += async (_, _) => await FlushAsync().ConfigureAwait(true);
    }

    public void Watch(string? root)
    {
        if (root is not null && _root is not null && WinPath.AreSame(root, _root))
        {
            return;
        }

        Stop();
        if (root is null || !Directory.Exists(root))
        {
            return;
        }

        try
        {
            var watcher = new FileSystemWatcher(root)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName,
                InternalBufferSize = 64 * 1024,
            };
            watcher.Deleted += (_, e) => _pending.Enqueue(e.FullPath);
            watcher.Renamed += (_, e) =>
            {
                // Moved out of the analysed folder or into the Recycle Bin: gone from where it was shown.
                if (!WinPath.IsSameOrUnder(e.FullPath, root) || e.FullPath.Contains(@"\$Recycle.Bin\", StringComparison.OrdinalIgnoreCase))
                {
                    _pending.Enqueue(e.OldFullPath);
                }
            };
            watcher.EnableRaisingEvents = true;
            _watcher = watcher;
            _root = root;
            _flush.Start();
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            Stop(); // live removal is a convenience; the scan stays valid until the next one
        }
    }

    public async Task FlushAsync()
    {
        if (_pending.IsEmpty)
        {
            return;
        }

        var batch = new List<RemovedPath>();
        while (_pending.TryDequeue(out var path))
        {
            batch.Add(new RemovedPath(path));
        }

        await _apply(batch).ConfigureAwait(true);
    }

    public void Stop()
    {
        _flush.Stop();
        _watcher?.Dispose();
        _watcher = null;
        _root = null;
        _pending.Clear();
    }

    public void Dispose() => Stop();
}

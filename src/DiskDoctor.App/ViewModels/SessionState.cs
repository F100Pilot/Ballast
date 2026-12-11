using DiskDoctor.App.Mvvm;
using DiskDoctor.Domain.Cleanup;
using DiskDoctor.Domain.Scanning;
using DiskDoctor.Domain.Suggestions;

namespace DiskDoctor.App.ViewModels;

/// <summary>State shared between sections: the latest completed scan and its suggestions.</summary>
public sealed class SessionState : ObservableObject
{
    private ScanResult? _lastScan;
    private IReadOnlyList<Suggestion> _suggestions = [];

    public event EventHandler? ScanCompleted;

    /// <summary>The current scan changed in place (files or folders deleted since it finished).</summary>
    public event EventHandler? ScanUpdated;

    /// <summary>Rebuilds suggestions after a change; set by the owner (needs the rule engine).</summary>
    public Func<ScanResult, IReadOnlyList<Suggestion>>? Suggest { get; set; }

    public ScanResult? LastScan
    {
        get => _lastScan;
        private set => Set(ref _lastScan, value);
    }

    public IReadOnlyList<Suggestion> Suggestions
    {
        get => _suggestions;
        private set => Set(ref _suggestions, value);
    }

    public void Publish(ScanResult scan, IReadOnlyList<Suggestion> suggestions)
    {
        LastScan = scan;
        Suggestions = suggestions;
        ScanCompleted?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Removes deleted paths from the current scan so every section stops showing them. UI thread only.</summary>
    public async Task<bool> ApplyRemovalsAsync(IReadOnlyCollection<RemovedPath> removed)
    {
        if (_lastScan is null || removed.Count == 0)
        {
            return false;
        }

        var pruned = ScanPruner.Prune(_lastScan, removed);
        if (ReferenceEquals(pruned, _lastScan))
        {
            return false;
        }

        LastScan = pruned;
        if (Suggest is { } suggest)
        {
            // Rule matching walks the whole tree: off the UI thread (the tree's lists are copy-on-write).
            var suggestions = await Task.Run(() => suggest(pruned)).ConfigureAwait(true);
            if (!ReferenceEquals(_lastScan, pruned))
            {
                return true; // a newer change or scan superseded this one; it raised its own event
            }

            Suggestions = suggestions;
        }

        ScanUpdated?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Paths actually removed by a cleanup category (recycled or deleted; commands are not path-based).</summary>
    public Task<bool> ApplyCleanupAsync(CategoryExecutionResult result) => ApplyRemovalsAsync(
        result.Items.Where(i => i.Result is ActionResult.Recycled or ActionResult.Deleted)
            .Select(i => new RemovedPath(i.Path, i.FreedBytes > 0 ? i.FreedBytes : null))
            .ToList());
}

using DiskDoctor.App.Mvvm;
using DiskDoctor.Domain.Scanning;
using DiskDoctor.Domain.Suggestions;

namespace DiskDoctor.App.ViewModels;

/// <summary>State shared between sections: the latest completed scan and its suggestions.</summary>
public sealed class SessionState : ObservableObject
{
    private ScanResult? _lastScan;
    private IReadOnlyList<Suggestion> _suggestions = [];

    public event EventHandler? ScanCompleted;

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
}

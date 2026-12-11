using System.Collections.ObjectModel;
using System.Windows.Media;

using DiskDoctor.App.Mvvm;
using DiskDoctor.Domain.Common;
using DiskDoctor.Domain.Suggestions;

namespace DiskDoctor.App.ViewModels;

public sealed record AdviceRow(string Title, string Size, string Advice, string Explanation, string ClassificationLabel, Brush ClassificationBrush, string Locations);

/// <summary>"Sistema" (US-8.2): advice the app never applies.</summary>
public sealed class SystemViewModel : ObservableObject
{
    private readonly SessionState _session;

    public SystemViewModel(SessionState session)
    {
        _session = session;
        session.ScanCompleted += (_, _) => Refresh();
        session.ScanUpdated += (_, _) => Refresh();
        Refresh();
    }

    public ObservableCollection<AdviceRow> Advice { get; } = [];

    public bool HasAdvice => Advice.Count > 0;

    public void Refresh()
    {
        Advice.Clear();
        foreach (var s in _session.Suggestions.Where(s => s.Advice is not null).OrderByDescending(s => s.EstimatedApparentBytes))
        {
            var locations = string.Join("\n", s.Locations.Take(3)) + (s.Locations.Count > 3 ? $"\n+{s.Locations.Count - 3}" : string.Empty);
            Advice.Add(new AdviceRow(s.Rule.Name, ByteFormatter.Format(s.EstimatedApparentBytes), s.Advice!, s.Rule.Explanation,
                Palette.ClassificationLabel(s.Rule.Classification), Palette.Classification(s.Rule.Classification), locations));
        }

        OnPropertyChanged(nameof(HasAdvice));
    }
}

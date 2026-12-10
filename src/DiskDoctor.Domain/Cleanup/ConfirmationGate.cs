namespace DiskDoctor.Domain.Cleanup;

/// <summary>
/// Anti-accident confirmation (ui-design.md §4): the execute action becomes available only after the
/// user acknowledged the review and a delay elapsed; permanent deletion also requires typing a word.
/// </summary>
public sealed class ConfirmationGate
{
    public const string PermanentConfirmationWord = "ELIMINAR";
    public static readonly TimeSpan DefaultDelay = TimeSpan.FromSeconds(3);

    private readonly TimeProvider _time;
    private DateTimeOffset? _acknowledgedAt;

    public ConfirmationGate(TimeProvider time, TimeSpan? delay = null)
    {
        _time = time ?? throw new ArgumentNullException(nameof(time));
        Delay = delay ?? DefaultDelay;
    }

    public TimeSpan Delay { get; }

    public bool IsAcknowledged => _acknowledgedAt is not null;

    public DeletionMode Mode { get; set; } = DeletionMode.RecycleBin;

    public string TypedConfirmation { get; set; } = string.Empty;

    public void Acknowledge(bool acknowledged) => _acknowledgedAt = acknowledged ? _time.GetUtcNow() : null;

    public TimeSpan Remaining =>
        _acknowledgedAt is { } at ? TimeSpan.FromTicks(Math.Max(0, (Delay - (_time.GetUtcNow() - at)).Ticks)) : Delay;

    public bool IsPermanentConfirmed =>
        string.Equals(TypedConfirmation.Trim(), PermanentConfirmationWord, StringComparison.Ordinal);

    public bool CanExecute =>
        IsAcknowledged && Remaining == TimeSpan.Zero && (Mode == DeletionMode.RecycleBin || IsPermanentConfirmed);
}

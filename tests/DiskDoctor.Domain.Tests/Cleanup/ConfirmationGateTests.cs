using DiskDoctor.Domain.Cleanup;
using DiskDoctor.Domain.Tests.Support;

namespace DiskDoctor.Domain.Tests.Cleanup;

[Trait("Story", "US-10.3")]
public sealed class ConfirmationGateTests
{
    private readonly ManualTimeProvider _time = new();

    [Fact]
    public void Cannot_execute_before_acknowledging()
    {
        var gate = new ConfirmationGate(_time);
        _time.Advance(TimeSpan.FromMinutes(5));

        Assert.False(gate.CanExecute);
    }

    [Fact]
    public void Execute_becomes_available_only_after_the_delay()
    {
        var gate = new ConfirmationGate(_time);
        gate.Acknowledge(true);

        Assert.False(gate.CanExecute);
        _time.Advance(TimeSpan.FromSeconds(2.9));
        Assert.False(gate.CanExecute);
        _time.Advance(TimeSpan.FromSeconds(0.2));
        Assert.True(gate.CanExecute);
        Assert.Equal(TimeSpan.Zero, gate.Remaining);
    }

    [Fact]
    public void Unchecking_resets_the_timer()
    {
        var gate = new ConfirmationGate(_time);
        gate.Acknowledge(true);
        _time.Advance(TimeSpan.FromSeconds(5));
        gate.Acknowledge(false);
        gate.Acknowledge(true);

        Assert.False(gate.CanExecute);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("eliminar", false)]
    [InlineData("ELIMINA", false)]
    [InlineData(" ELIMINAR ", true)]
    public void Permanent_deletion_requires_typing_the_word(string typed, bool expected)
    {
        var gate = new ConfirmationGate(_time) { Mode = DeletionMode.Permanent, TypedConfirmation = typed };
        gate.Acknowledge(true);
        _time.Advance(TimeSpan.FromSeconds(10));

        Assert.Equal(expected, gate.CanExecute);
    }
}

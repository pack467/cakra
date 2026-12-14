using Client.Service.Commands;
using FluentAssertions;
using Shared.Protocol;
using Lock = Shared.Protocol.Lock;

namespace Client.Service.Tests;

public class PowerCommandValidatorTests
{
    private static readonly Guid CommandId = Guid.Parse("11111111-2222-3333-4444-555555555555");
    private static readonly DateTimeOffset IssuedAt = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(-1)]
    [InlineData(-10)]
    [InlineData(int.MinValue)]
    [InlineData(PowerCommandValidator.MaxDelaySeconds + 1)]
    [InlineData(int.MaxValue)]
    public void RejectsOutOfRangeDelaySecondsForShutdownAndRestart(int delaySeconds)
    {
        var shutdown = new Shutdown(CommandId, IssuedAt, delaySeconds);
        PowerCommandValidator.TryValidate(shutdown, out var shutdownAck).Should().BeFalse();
        shutdownAck.Should().NotBeNull();
        shutdownAck!.CommandId.Should().Be(CommandId);
        shutdownAck.Success.Should().BeFalse();
        shutdownAck.Error.Should().NotBeNullOrWhiteSpace();

        var restart = new Restart(CommandId, IssuedAt, delaySeconds);
        PowerCommandValidator.TryValidate(restart, out var restartAck).Should().BeFalse();
        restartAck.Should().NotBeNull();
        restartAck!.CommandId.Should().Be(CommandId);
        restartAck.Success.Should().BeFalse();
        restartAck.Error.Should().NotBeNullOrWhiteSpace();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    [InlineData(PowerCommandValidator.MaxDelaySeconds)]
    public void AcceptsValidDelaySecondsAndNonPowerCommands(int delaySeconds)
    {
        PowerCommandValidator.TryValidate(new Shutdown(CommandId, IssuedAt, delaySeconds), out var sAck).Should().BeTrue();
        sAck.Should().BeNull();

        PowerCommandValidator.TryValidate(new Restart(CommandId, IssuedAt, delaySeconds), out var rAck).Should().BeTrue();
        rAck.Should().BeNull();

        PowerCommandValidator.TryValidate(new Lock(CommandId, IssuedAt), out var lAck).Should().BeTrue();
        lAck.Should().BeNull();
    }
}

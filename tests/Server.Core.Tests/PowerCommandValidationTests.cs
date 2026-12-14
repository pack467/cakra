using FluentAssertions;
using Server.Core.Devices;
using Shared.Protocol;
using Lock = Shared.Protocol.Lock;

namespace Server.Core.Tests;

public class PowerCommandValidationTests
{
    private static readonly Guid DeviceId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
    private static readonly Guid CommandId = Guid.Parse("11111111-2222-3333-4444-555555555555");
    private static readonly DateTimeOffset IssuedAt = new(2026, 12, 14, 19, 0, 0, TimeSpan.FromHours(7));

    [Theory]
    [InlineData(-1)]
    [InlineData(-60)]
    [InlineData(int.MinValue)]
    [InlineData(PowerCommandPolicy.MaxDelaySeconds + 1)]
    [InlineData(int.MaxValue)]
    public void ServerRejectsOutOfRangeDelaySecondsWhenCreatingDeviceCommand(int delaySeconds)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            DeviceCommand.FromServerCommand(DeviceId, new Shutdown(CommandId, IssuedAt, delaySeconds)));

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            DeviceCommand.FromServerCommand(DeviceId, new Restart(CommandId, IssuedAt, delaySeconds)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    [InlineData(PowerCommandPolicy.MaxDelaySeconds)]
    public void ServerAcceptsValidDelaySecondsAndOtherCommands(int delaySeconds)
    {
        var shutdownRecord = DeviceCommand.FromServerCommand(DeviceId, new Shutdown(CommandId, IssuedAt, delaySeconds));
        shutdownRecord.Id.Should().Be(CommandId);
        shutdownRecord.DeviceId.Should().Be(DeviceId);
        shutdownRecord.Type.Should().Be(nameof(Shutdown));
        shutdownRecord.IssuedAt.Offset.Should().Be(TimeSpan.Zero);

        var restartRecord = DeviceCommand.FromServerCommand(DeviceId, new Restart(CommandId, IssuedAt, delaySeconds));
        restartRecord.Type.Should().Be(nameof(Restart));

        var lockRecord = DeviceCommand.FromServerCommand(DeviceId, new Lock(CommandId, IssuedAt));
        lockRecord.Type.Should().Be(nameof(Lock));
    }
}

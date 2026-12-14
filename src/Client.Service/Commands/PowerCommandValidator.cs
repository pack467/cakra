using Shared.Protocol;

namespace Client.Service.Commands;

/// <summary>
/// Validates incoming power commands on the Windows client before invoking OS shutdown/restart APIs.
/// Valid delay range: <see cref="MinDelaySeconds"/> (0, immediate) through <see cref="MaxDelaySeconds"/>
/// (3,600 seconds / 1 hour, preventing multi-day stuck timers while allowing operator warning delays).
/// </summary>
public static class PowerCommandValidator
{
    public const int MinDelaySeconds = 0;
    public const int MaxDelaySeconds = 3_600;

    public static bool TryValidate(ServerCommand command, out CommandAck? rejectionAck)
    {
        ArgumentNullException.ThrowIfNull(command);

        var delay = command switch
        {
            Shutdown shutdown => shutdown.DelaySeconds,
            Restart restart => restart.DelaySeconds,
            _ => (int?)null,
        };

        if (delay is < MinDelaySeconds or > MaxDelaySeconds)
        {
            rejectionAck = new CommandAck(
                command.CommandId,
                Success: false,
                Error: $"{command.GetType().Name} DelaySeconds must be between {MinDelaySeconds} and {MaxDelaySeconds}, but got {delay.Value}.");
            return false;
        }

        rejectionAck = null;
        return true;
    }
}

namespace Shared.Protocol;

public interface IClientCallbacks
{
    Task SessionStart(SessionStart command);
    Task SessionExtended(SessionExtended command);
    Task SessionEnd(SessionEnd command);
    Task Lock(Lock command);
    Task Unlock(Unlock command);
    Task Message(Message command);
    Task Shutdown(Shutdown command);
    Task Restart(Restart command);
    Task PolicyUpdate(PolicyUpdate command);
    Task UpdateAvailable(UpdateAvailable command);
    Task RemoteSessionRequest(RemoteSessionRequest command);
}

namespace Shared.Protocol;

public interface IClientHub
{
    Task Hello(Hello message);
    Task<HeartbeatReply> Heartbeat(Heartbeat message);
    Task LoginRequest(LoginRequest message);
    Task LogoutRequest(LogoutRequest message);
    Task ChatMessage(ChatMessage message);
    Task Telemetry(Telemetry message);
    Task TamperEvent(TamperEvent message);
    Task PrintEvent(PrintEvent message);
    Task CommandAck(CommandAck message);
}

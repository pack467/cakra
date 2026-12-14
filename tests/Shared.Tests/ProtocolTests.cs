using System.Text.Json;
using Shared;
using Shared.Protocol;
using Lock = Shared.Protocol.Lock;

namespace Billing.Tests.SharedProject;

public class ProtocolTests
{
    private static readonly Guid DeviceId = Guid.Parse("3e9022a8-3a4a-4ff7-ba97-512812c6c72a");
    private static readonly Guid SessionId = Guid.Parse("ff03c8f5-aae4-479b-89ce-95e6ea4b104e");
    private static readonly Guid CommandId = Guid.Parse("ea70e740-96fd-4c72-b06f-5fa5a8285f37");
    private static readonly DateTimeOffset ServerTime = new(2026, 12, 14, 3, 0, 0, TimeSpan.Zero);
    private static readonly SessionInfo ActiveSession = new(SessionId, ServerTime.AddMinutes(-15), 2_700, 12_500, "Rani");

    [Fact]
    public void ClientMessagesRoundTripWithSignalRJsonDefaults()
    {
        AssertRoundTrips(new Hello(DeviceId, "1.2.3", "PC-01", "00:11:22:33:44:55") { ProtocolVersion = 2 });
        AssertRoundTrips(new Heartbeat(DeviceId, ClientSessionState.Active, int.MaxValue + 120L));
        AssertRoundTrips(new LoginRequest("rani", "049371"));
        AssertRoundTrips(new LogoutRequest());
        AssertRoundTrips(new ChatMessage("Tolong tambah waktu"));
        AssertRoundTrips(new Telemetry(51.5, 62.5, 27.5, 72.5, 8_000_000_000, 16_000_000_000,
            64_000_000_000, 512_000_000_000, true));
        AssertRoundTrips(new TamperEvent("ClockChanged", "System clock moved"));
        AssertRoundTrips(new PrintEvent(3, "Cashier Printer", "invoice.pdf"));
        AssertRoundTrips(new CommandAck(CommandId, true, null));
        AssertRoundTrips(new CommandAck(CommandId, false, "Command unavailable"));
    }

    [Fact]
    public void HeartbeatReplyRoundTripsWithoutASessionOrWithNullableSessionDetails()
    {
        AssertRoundTrips(ActiveSession);
        AssertRoundTrips(new HeartbeatReply(ServerTime, ActiveSession));
        AssertRoundTrips(new HeartbeatReply(ServerTime, null));
        AssertRoundTrips(new HeartbeatReply(ServerTime, new SessionInfo(SessionId, ServerTime, null, null, null)));
        AssertRoundTrips(new Telemetry(null, null, null, null, null, null, null, null, null));
    }

    [Fact]
    public void HeartbeatReplyUsesCamelCaseAndPreservesIntegerRupiah()
    {
        var reply = new HeartbeatReply(ServerTime, ActiveSession with { BalanceRupiah = long.MaxValue });
        var json = JsonSerializer.SerializeToElement(reply, JsonSerializerOptions.Web);

        Assert.Equal(ServerTime, json.GetProperty("serverTimeUtc").GetDateTimeOffset());
        var session = json.GetProperty("session");
        Assert.Equal(SessionId, session.GetProperty("sessionId").GetGuid());
        Assert.Equal(2_700, session.GetProperty("remainingSeconds").GetInt64());
        Assert.Equal(long.MaxValue, session.GetProperty("balanceRupiah").GetInt64());
        AssertRoundTrips(reply);
    }

    [Fact]
    public void ServerCommandsRoundTripThroughTheBaseType()
    {
        AssertCommandRoundTrips(new SessionStart(CommandId, ServerTime, ActiveSession), "SessionStart");
        AssertCommandRoundTrips(new SessionExtended(CommandId, ServerTime, ActiveSession), "SessionExtended");
        AssertCommandRoundTrips(new SessionEnd(CommandId, ServerTime, SessionId), "SessionEnd");
        AssertCommandRoundTrips(new Lock(CommandId, ServerTime), "Lock");
        AssertCommandRoundTrips(new Unlock(CommandId, ServerTime), "Unlock");
        AssertCommandRoundTrips(new Message(CommandId, ServerTime, "Waktu hampir habis"), "Message");
        AssertCommandRoundTrips(new Shutdown(CommandId, ServerTime, 20), "Shutdown");
        AssertCommandRoundTrips(new Restart(CommandId, ServerTime, 30), "Restart");
        var packageUri = new Uri("https://billing.example/update.zip");
        AssertCommandRoundTrips(new UpdateAvailable(CommandId, ServerTime, "1.2.4", packageUri), "UpdateAvailable");
        AssertCommandRoundTrips(new RemoteSessionRequest(CommandId, ServerTime, SessionId), "RemoteSessionRequest");
    }

    [Fact]
    public void PolicyUpdatesPreserveThePolicyJsonAndVersion()
    {
        using var policy = JsonDocument.Parse("""
            {"blockedApplications":["example.exe"],"settings":{"showWarning":true}}
            """);
        var command = new PolicyUpdate(CommandId, ServerTime, 42, policy.RootElement);
        var result = RoundTripCommand(command, "PolicyUpdate");

        Assert.Equal(command.Version, result.Version);
        Assert.True(JsonElement.DeepEquals(command.Policy, result.Policy));
    }

    [Fact]
    public void HubInterfacesUseTheProtocolMessageNamesAndTypes()
    {
        AssertHubMethods<IClientHub>("Hello", "Heartbeat", "LoginRequest", "LogoutRequest", "ChatMessage",
            "Telemetry", "TamperEvent", "PrintEvent", "CommandAck");
        AssertHubMethods<IClientCallbacks>("SessionStart", "SessionExtended", "SessionEnd", "Lock", "Unlock",
            "Message", "Shutdown", "Restart", "PolicyUpdate", "UpdateAvailable", "RemoteSessionRequest");
    }

    [Fact]
    public void ProtocolConstantsAndHelloDefaultMatchVersionOne()
    {
        var hello = new Hello(DeviceId, "1.2.3", "PC-01", "00:11:22:33:44:55");

        Assert.Equal("/hubs/client", ProtocolConstants.HubRoute);
        Assert.Equal(5, ProtocolConstants.HeartbeatIntervalSeconds);
        Assert.Equal(1, ProtocolConstants.ProtocolVersion);
        Assert.Equal(ProtocolConstants.ProtocolVersion, hello.ProtocolVersion);
    }

    [Fact]
    public void LoginRequestDoesNotExposeThePinInItsTextRepresentation()
    {
        var request = new LoginRequest("rani", "049371");

        Assert.DoesNotContain(request.Pin, request.ToString(), StringComparison.Ordinal);
    }

    private static void AssertRoundTrips<T>(T message)
    {
        var json = JsonSerializer.Serialize(message, JsonSerializerOptions.Web);

        Assert.Equal(message, JsonSerializer.Deserialize<T>(json, JsonSerializerOptions.Web));
    }

    private static void AssertCommandRoundTrips<T>(T command, string discriminator) where T : ServerCommand =>
        Assert.Equal(command, RoundTripCommand(command, discriminator));

    private static T RoundTripCommand<T>(T command, string discriminator) where T : ServerCommand
    {
        var json = JsonSerializer.SerializeToElement<ServerCommand>(command, JsonSerializerOptions.Web);

        Assert.Equal(discriminator, json.GetProperty("$type").GetString());
        Assert.Equal(command.CommandId, json.GetProperty("commandId").GetGuid());
        Assert.Equal(command.IssuedAt, json.GetProperty("issuedAt").GetDateTimeOffset());

        return Assert.IsType<T>(json.Deserialize<ServerCommand>(JsonSerializerOptions.Web));
    }

    private static void AssertHubMethods<T>(params string[] expectedNames)
    {
        var methods = typeof(T).GetMethods();
        var actualNames = methods.Select(method => method.Name).Order(StringComparer.Ordinal);
        Assert.Equal(expectedNames.Order(StringComparer.Ordinal), actualNames);

        foreach (var method in methods)
        {
            Assert.Equal(method.Name, Assert.Single(method.GetParameters()).ParameterType.Name);
            var expectedReturnType = method.Name == "Heartbeat" ? typeof(Task<HeartbeatReply>) : typeof(Task);
            Assert.Equal(expectedReturnType, method.ReturnType);
        }
    }
}

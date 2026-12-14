using System.Text.Json;
using System.Text.Json.Serialization;

namespace Shared.Protocol;

[JsonDerivedType(typeof(SessionStart), "SessionStart")]
[JsonDerivedType(typeof(SessionExtended), "SessionExtended")]
[JsonDerivedType(typeof(SessionEnd), "SessionEnd")]
[JsonDerivedType(typeof(Lock), "Lock")]
[JsonDerivedType(typeof(Unlock), "Unlock")]
[JsonDerivedType(typeof(Message), "Message")]
[JsonDerivedType(typeof(Shutdown), "Shutdown")]
[JsonDerivedType(typeof(Restart), "Restart")]
[JsonDerivedType(typeof(PolicyUpdate), "PolicyUpdate")]
[JsonDerivedType(typeof(UpdateAvailable), "UpdateAvailable")]
[JsonDerivedType(typeof(RemoteSessionRequest), "RemoteSessionRequest")]
public abstract record ServerCommand(Guid CommandId, DateTimeOffset IssuedAt);

public sealed record SessionStart(Guid CommandId, DateTimeOffset IssuedAt, SessionInfo Session)
    : ServerCommand(CommandId, IssuedAt);

public sealed record SessionExtended(Guid CommandId, DateTimeOffset IssuedAt, SessionInfo Session)
    : ServerCommand(CommandId, IssuedAt);

public sealed record SessionEnd(Guid CommandId, DateTimeOffset IssuedAt, Guid SessionId)
    : ServerCommand(CommandId, IssuedAt);

public sealed record Lock(Guid CommandId, DateTimeOffset IssuedAt)
    : ServerCommand(CommandId, IssuedAt);

public sealed record Unlock(Guid CommandId, DateTimeOffset IssuedAt)
    : ServerCommand(CommandId, IssuedAt);

public sealed record Message(Guid CommandId, DateTimeOffset IssuedAt, string Text)
    : ServerCommand(CommandId, IssuedAt);

public sealed record Shutdown(Guid CommandId, DateTimeOffset IssuedAt, int DelaySeconds = 10)
    : ServerCommand(CommandId, IssuedAt);

public sealed record Restart(Guid CommandId, DateTimeOffset IssuedAt, int DelaySeconds = 10)
    : ServerCommand(CommandId, IssuedAt);

public sealed record PolicyUpdate(Guid CommandId, DateTimeOffset IssuedAt, long Version, JsonElement Policy)
    : ServerCommand(CommandId, IssuedAt);

public sealed record UpdateAvailable(Guid CommandId, DateTimeOffset IssuedAt, string Version, Uri PackageUri)
    : ServerCommand(CommandId, IssuedAt);

public sealed record RemoteSessionRequest(Guid CommandId, DateTimeOffset IssuedAt, Guid RemoteSessionId)
    : ServerCommand(CommandId, IssuedAt);

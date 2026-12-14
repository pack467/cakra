namespace Server.Core.Audit;

public sealed class AuditLog
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public string Actor { get; set; } = string.Empty;

    public string Action { get; set; } = string.Empty;

    public string Target { get; set; } = string.Empty;

    public string DetailJson { get; set; } = "{}";

    public DateTimeOffset CreatedAt { get; set; }
}

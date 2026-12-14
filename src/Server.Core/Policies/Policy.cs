namespace Server.Core.Policies;

public sealed class Policy
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public string Name { get; set; } = string.Empty;

    public string BlocklistJson { get; set; } = "[]";

    public string AllowlistJson { get; set; } = "[]";

    public string LauncherJson { get; set; } = "[]";
}

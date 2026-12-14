namespace Server.Core.Settings;

public sealed class Setting
{
    public string Key { get; set; } = string.Empty;

    public string ValueJson { get; set; } = "{}";
}

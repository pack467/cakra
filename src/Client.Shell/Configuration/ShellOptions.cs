using System.IO;
using System.Text;
using System.Text.Json;

namespace Client.Shell.Configuration;

public sealed record ShellTheme(
    string CafeName,
    string? LogoUrl,
    string AccentColor)
{
    public static ShellTheme Default { get; } = new("Cakra Net", null, "#0f172a");
}

public sealed class ShellOptions
{
    public string PipeName { get; set; } = "Billing.Shell";

    public bool DevMode { get; set; }

    public bool Windowed { get; set; }

    public string? DevWebServerUrl { get; set; }

    public string UserDataDirectory { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Cakra",
        "ShellWebView2");

    public string ThemeCachePath { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Cakra",
        "shell-theme.json");

    public string? LogFilePath { get; set; }

    public static ShellOptions Parse(
        IReadOnlyList<string> args,
        IReadOnlyDictionary<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(environment);

        var options = new ShellOptions();

        if (TryGetEnv(environment, "Shell__PipeName", out var envPipe) && !string.IsNullOrWhiteSpace(envPipe))
        {
            options.PipeName = envPipe.Trim();
        }

        if (TryGetEnv(environment, "Shell__DevMode", out var envDev) && bool.TryParse(envDev, out var parsedDev))
        {
            options.DevMode = parsedDev;
        }

        if (TryGetEnv(environment, "Shell__Windowed", out var envWindowed) && bool.TryParse(envWindowed, out var parsedWindowed))
        {
            options.Windowed = parsedWindowed;
        }

        if (TryGetEnv(environment, "Shell__DevWebServerUrl", out var envDevUrl) && !string.IsNullOrWhiteSpace(envDevUrl))
        {
            options.DevWebServerUrl = envDevUrl.Trim();
        }

        if (TryGetEnv(environment, "Shell__UserDataDirectory", out var envUserData) && !string.IsNullOrWhiteSpace(envUserData))
        {
            options.UserDataDirectory = envUserData.Trim();
        }

        if (TryGetEnv(environment, "Shell__ThemeCachePath", out var envTheme) && !string.IsNullOrWhiteSpace(envTheme))
        {
            options.ThemeCachePath = envTheme.Trim();
        }

        if (TryGetEnv(environment, "Shell__LogFilePath", out var envLog) && !string.IsNullOrWhiteSpace(envLog))
        {
            options.LogFilePath = envLog.Trim();
        }

        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            if (string.Equals(arg, "--dev", StringComparison.OrdinalIgnoreCase))
            {
                options.DevMode = true;
            }
            else if (string.Equals(arg, "--windowed", StringComparison.OrdinalIgnoreCase))
            {
                options.Windowed = true;
            }
            else if (TryReadArgValue(args, ref i, "--pipe", out var pipe) && !string.IsNullOrWhiteSpace(pipe))
            {
                options.PipeName = pipe.Trim();
            }
            else if (TryReadArgValue(args, ref i, "--dev-url", out var devUrl) && !string.IsNullOrWhiteSpace(devUrl))
            {
                options.DevWebServerUrl = devUrl.Trim();
            }
            else if (TryReadArgValue(args, ref i, "--user-data-dir", out var userData) && !string.IsNullOrWhiteSpace(userData))
            {
                options.UserDataDirectory = userData.Trim();
            }
            else if (TryReadArgValue(args, ref i, "--theme-cache", out var themePath) && !string.IsNullOrWhiteSpace(themePath))
            {
                options.ThemeCachePath = themePath.Trim();
            }
            else if (TryReadArgValue(args, ref i, "--log-file", out var logFile) && !string.IsNullOrWhiteSpace(logFile))
            {
                options.LogFilePath = logFile.Trim();
            }
        }

        return options;
    }

    public static IReadOnlyDictionary<string, string?> ReadProcessEnvironment()
    {
        var dict = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (System.Collections.DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            if (entry.Key is string key)
            {
                dict[key] = entry.Value as string;
            }
        }

        return dict;
    }

    private static bool TryGetEnv(IReadOnlyDictionary<string, string?> env, string key, out string? value)
    {
        foreach (var kvp in env)
        {
            if (string.Equals(kvp.Key, key, StringComparison.OrdinalIgnoreCase))
            {
                value = kvp.Value;
                return true;
            }
        }

        value = null;
        return false;
    }

    private static bool TryReadArgValue(IReadOnlyList<string> args, ref int index, string flag, out string? value)
    {
        var current = args[index];
        var prefix = flag + "=";
        if (current.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            value = current[prefix.Length..];
            return true;
        }

        if (string.Equals(current, flag, StringComparison.OrdinalIgnoreCase) && index + 1 < args.Count)
        {
            value = args[++index];
            return true;
        }

        value = null;
        return false;
    }
}

public sealed class ThemeCacheStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly string cacheFilePath;

    public ThemeCacheStore(string cacheFilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheFilePath);
        this.cacheFilePath = cacheFilePath;
    }

    public ShellTheme Load()
    {
        if (!File.Exists(cacheFilePath))
        {
            return ShellTheme.Default;
        }

        try
        {
            var json = File.ReadAllText(cacheFilePath, Encoding.UTF8);
            var parsed = JsonSerializer.Deserialize<ShellTheme>(json, JsonOptions);
            return parsed is null || string.IsNullOrWhiteSpace(parsed.CafeName)
                ? ShellTheme.Default
                : parsed;
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return ShellTheme.Default;
        }
    }

    public void Save(ShellTheme theme)
    {
        ArgumentNullException.ThrowIfNull(theme);
        var dir = Path.GetDirectoryName(cacheFilePath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var json = JsonSerializer.Serialize(theme, JsonOptions);
        var tempPath = $"{cacheFilePath}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(tempPath, json, Utf8NoBom);
        File.Move(tempPath, cacheFilePath, overwrite: true);
    }
}

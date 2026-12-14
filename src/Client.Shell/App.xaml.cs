using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using Client.Shell.Configuration;
using Client.Shell.Coordination;
using Client.Shell.Ipc;
using Client.Shell.Windows;

namespace Client.Shell;

[SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "WPF Application lifecycle disposes owned resources in OnExit.")]
public partial class App : Application
{
    private readonly Lock logSync = new();
    private Mutex? singleInstanceMutex;
    private CancellationTokenSource? shutdownCts;
    private ShellPipeClient? pipeClient;
    private ShellSessionCoordinator? coordinator;
    private WpfShellWindowManager? windowManager;
    private string? logFilePath;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var options = ShellOptions.Parse(e.Args, ShellOptions.ReadProcessEnvironment());
        logFilePath = options.LogFilePath;

        var mutexName = $"Local\\Cakra.Client.Shell.{options.PipeName}";
        singleInstanceMutex = new Mutex(initiallyOwned: true, name: mutexName, out var createdNew);
        if (!createdNew)
        {
            WriteLog($"Another Client.Shell instance is already running for pipe '{options.PipeName}'; exiting.");
            Shutdown(0);
            return;
        }

        WriteLog($"Client.Shell starting (PipeName={options.PipeName}, DevMode={options.DevMode}, Windowed={options.Windowed}).");

        var themeStore = new ThemeCacheStore(options.ThemeCachePath);
        var initialTheme = themeStore.Load();

        var timeProvider = TimeProvider.System;
        var screenProvider = new Win32ScreenProvider();
        pipeClient = new ShellPipeClient(options.PipeName, timeProvider, WriteLog);
        windowManager = new WpfShellWindowManager(this, options, WriteLog);
        coordinator = new ShellSessionCoordinator(
            options,
            pipeClient,
            screenProvider,
            windowManager,
            initialTheme,
            timeProvider,
            WriteLog);

        windowManager.AttachCoordinator(coordinator);
        coordinator.Start();

        shutdownCts = new CancellationTokenSource();
        _ = Task.Run(() => pipeClient.RunAsync(shutdownCts.Token));
    }

    protected override void OnExit(ExitEventArgs e)
    {
        coordinator?.AuthorizeShutdown();
        shutdownCts?.Cancel();
        coordinator?.Dispose();
        windowManager?.Dispose();
        pipeClient?.Dispose();
        shutdownCts?.Dispose();
        singleInstanceMutex?.Dispose();

        WriteLog("Client.Shell exited cleanly.");
        base.OnExit(e);
    }

    private void WriteLog(string message)
    {
        var line = string.Format(
            CultureInfo.InvariantCulture,
            "[{0:O}] {1}",
            TimeProvider.System.GetUtcNow(),
            message);

        try
        {
            Console.WriteLine(line);
        }
        catch (IOException)
        {
        }

        if (string.IsNullOrWhiteSpace(logFilePath))
        {
            return;
        }

        lock (logSync)
        {
            try
            {
                var dir = Path.GetDirectoryName(logFilePath);
                if (!string.IsNullOrWhiteSpace(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                File.AppendAllText(logFilePath, line + Environment.NewLine, Encoding.UTF8);
            }
            catch (IOException)
            {
            }
        }
    }
}

namespace Client.Shell.Coordination;

public enum ShellDisplayMode
{
    Locked = 0,
    ActiveOverlay = 1,
}

public sealed record ScreenBounds(
    double Left,
    double Top,
    double Width,
    double Height,
    bool IsPrimary);

public interface IScreenProvider
{
    IReadOnlyList<ScreenBounds> GetScreens();
}

public interface IShellWindowManager
{
    void ShowLockScreen(
        ScreenBounds primaryScreen,
        IReadOnlyList<ScreenBounds> secondaryScreens,
        bool windowed);

    void ShowOverlay(ScreenBounds primaryScreen, bool collapsed);

    void SetOverlayCollapsed(bool collapsed);

    void RefocusLockScreen();

    void PostJsonToWebViews(string json);

    void RequestApplicationShutdown();
}

using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using Client.Shell.Coordination;

namespace Client.Shell.Windows;

internal sealed partial class CurtainWindow : Window
{
    private readonly ShellSessionCoordinator coordinator;

    public CurtainWindow(ShellSessionCoordinator coordinator)
    {
        ArgumentNullException.ThrowIfNull(coordinator);
        this.coordinator = coordinator;
        InitializeComponent();

        Closing += OnClosing;
        PreviewKeyDown += OnPreviewKeyDown;
    }

    public void ApplyBounds(ScreenBounds bounds)
    {
        Left = bounds.Left;
        Top = bounds.Top;
        Width = bounds.Width;
        Height = bounds.Height;
        Topmost = true;
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (!coordinator.ShouldAllowWindowClose())
        {
            e.Cancel = true;
        }
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var modifiers = Keyboard.Modifiers;

        if (key == Key.F4 && modifiers.HasFlag(ModifierKeys.Alt) && !coordinator.ShouldAllowWindowClose())
        {
            e.Handled = true;
            return;
        }

        if (coordinator.HandleDevExitShortcut(
            ctrl: modifiers.HasFlag(ModifierKeys.Control),
            shift: modifiers.HasFlag(ModifierKeys.Shift),
            alt: modifiers.HasFlag(ModifierKeys.Alt),
            isKeyQ: key == Key.Q))
        {
            e.Handled = true;
        }
    }
}

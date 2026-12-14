using System.Runtime.InteropServices;
using System.Windows;
using Client.Shell.Coordination;

namespace Client.Shell.Windows;

internal sealed class Win32ScreenProvider : IScreenProvider
{
    private const uint MonitorInfoPrimaryFlag = 1;

    public IReadOnlyList<ScreenBounds> GetScreens()
    {
        var results = new List<ScreenBounds>();
        var scaleX = 1.0;
        var scaleY = 1.0;

        var app = Application.Current;
        if (app is not null)
        {
            void ReadDpiScale()
            {
                if (app.MainWindow is { } window)
                {
                    var source = PresentationSource.FromVisual(window);
                    if (source?.CompositionTarget is not null)
                    {
                        scaleX = source.CompositionTarget.TransformToDevice.M11;
                        scaleY = source.CompositionTarget.TransformToDevice.M22;
                    }
                }
            }

            if (app.Dispatcher.CheckAccess())
            {
                ReadDpiScale();
            }
            else if (!app.Dispatcher.HasShutdownStarted)
            {
                app.Dispatcher.Invoke(ReadDpiScale);
            }
        }

        EnumDisplayMonitors(
            IntPtr.Zero,
            IntPtr.Zero,
            (IntPtr hMonitor, IntPtr _, ref Rect _, IntPtr _) =>
            {
                var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
                if (GetMonitorInfo(hMonitor, ref info))
                {
                    var left = info.Monitor.Left / scaleX;
                    var top = info.Monitor.Top / scaleY;
                    var width = (info.Monitor.Right - info.Monitor.Left) / scaleX;
                    var height = (info.Monitor.Bottom - info.Monitor.Top) / scaleY;
                    var isPrimary = (info.Flags & MonitorInfoPrimaryFlag) != 0;
                    results.Add(new ScreenBounds(left, top, width, height, isPrimary));
                }

                return true;
            },
            IntPtr.Zero);

        if (results.Count == 0)
        {
            results.Add(new ScreenBounds(
                0,
                0,
                SystemParameters.PrimaryScreenWidth,
                SystemParameters.PrimaryScreenHeight,
                IsPrimary: true));
        }

        return results;
    }

    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, ref Rect lprcMonitor, IntPtr dwData);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MonitorInfo lpmi);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
    }
}

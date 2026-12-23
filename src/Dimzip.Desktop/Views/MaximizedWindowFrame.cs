using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Dimzip.Desktop.Views;

internal static class MaximizedWindowFrame
{
    private const uint MonitorDefaultToNearest = 2;

    internal static Thickness GetWorkAreaPadding(HwndSource source)
    {
        var hwnd = source.Handle;
        var monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        var origin = new NativePoint();
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info) ||
            !GetClientRect(hwnd, out var client) || !ClientToScreen(hwnd, ref origin) ||
            source.CompositionTarget is not { } target)
            return default;

        // WindowChrome clips the outer frame to the work area. Layout still uses the
        // full HWND client size, so move content inside the visible rectangle.
        var toDip = target.TransformFromDevice;
        return new Thickness(
            Math.Max(0, info.Work.Left - origin.X) * toDip.M11,
            Math.Max(0, info.Work.Top - origin.Y) * toDip.M22,
            Math.Max(0, origin.X + client.Right - info.Work.Right) * toDip.M11,
            Math.Max(0, origin.Y + client.Bottom - info.Work.Bottom) * toDip.M22);
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr hwnd, out NativeRect rect);

    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(IntPtr hwnd, ref NativePoint point);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Monitor, Work;
        public uint Flags;
    }
}

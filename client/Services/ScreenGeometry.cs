using System.Drawing;
using System.Runtime.InteropServices;

namespace BelfProctor.Services;

internal static class ScreenGeometry
{
    private const int VirtualLeft = 76;
    private const int VirtualTop = 77;
    private const int VirtualWidth = 78;
    private const int VirtualHeight = 79;

    public static Rectangle GetVirtualScreenBounds()
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Win32 screen geometry is only available on Windows.");
        var width = GetSystemMetrics(VirtualWidth);
        var height = GetSystemMetrics(VirtualHeight);
        if (width <= 0 || height <= 0)
            throw new InvalidOperationException("Windows did not report a valid virtual screen size.");
        return new Rectangle(GetSystemMetrics(VirtualLeft), GetSystemMetrics(VirtualTop), width, height);
    }

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);
}

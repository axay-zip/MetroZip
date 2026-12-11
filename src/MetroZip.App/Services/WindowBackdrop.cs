using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace MetroZip.App.Services;

internal static class WindowBackdrop
{
    public static void Apply(Window window, bool dark)
    {
        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;

        int darkValue = dark ? 1 : 0;
        DwmSetWindowAttribute(hwnd, 20, ref darkValue, sizeof(int));
        int mica = 2;
        DwmSetWindowAttribute(hwnd, 38, ref mica, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}

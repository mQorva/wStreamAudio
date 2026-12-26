using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;

namespace wStreamAudio.Services;

internal static class AppInfo
{
    /// <summary>Versionsnummer ohne Build-Zusatz, z.B. „1.2.3".</summary>
    public static string Version { get; } =
        (Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "").Split('+')[0];

    /// <summary>Anzeigeskalierung des Fensters (1,0 = 100 %). Anders als XamlRoot schon vor dem ersten Anzeigen verfügbar.</summary>
    public static double ScaleOf(Window window)
    {
        var dpi = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(window));
        return dpi == 0 ? 1.0 : dpi / 96.0;
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);
}

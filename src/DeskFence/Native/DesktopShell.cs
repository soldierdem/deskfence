using static DeskFence.Native.NativeMethods;

namespace DeskFence.Native;

/// <summary>
/// Masaüstü (Progman / WorkerW) pencerelerini bulmak için yardımcılar.
/// Yalnızca pencere sorgulama yapılır; Explorer sürecine hiçbir şey yüklenmez.
/// </summary>
internal static class DesktopShell
{
    /// <summary>
    /// Masaüstü ikonlarını barındıran (SHELLDLL_DefView'in ebeveyni olan) üst düzey pencereyi döndürür.
    /// Win11 24H2+'da bu genelde Progman'dır; Win10'da duvar kağıdı değişiminden sonra bir WorkerW olabilir.
    /// </summary>
    public static IntPtr FindDesktopHost()
    {
        IntPtr progman = FindWindow("Progman", null);
        if (progman != IntPtr.Zero && FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
            return progman;

        IntPtr host = IntPtr.Zero;
        EnumWindows((hWnd, _) =>
        {
            if (FindWindowEx(hWnd, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
            {
                host = hWnd;
                return false;
            }
            return true;
        }, IntPtr.Zero);

        return host != IntPtr.Zero ? host : progman;
    }

    /// <summary>Pencere masaüstünün kendisine mi (Progman/WorkerW) ait?</summary>
    public static bool IsDesktopWindow(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero) return false;
        string cls = GetClassName(hWnd);
        return cls is "Progman" or "WorkerW";
    }
}

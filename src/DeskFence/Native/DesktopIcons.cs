using static DeskFence.Native.NativeMethods;

namespace DeskFence.Native;

/// <summary>
/// Windows'un kendi masaüstü simgelerini gösterir/gizler.
/// <para>
/// Masaüstü sağ tık menüsündeki "Görünüm &gt; Masaüstü simgelerini göster" komutunun aynısını
/// (SHELLDLL_DefView'e WM_COMMAND 0x7402) gönderir. Böylece durumu Explorer kendisi yönetir,
/// kayıt defterine (HideIcons) kendisi yazar ve Explorer yeniden başlasa da tutarlı kalır.
/// ListView'i doğrudan ShowWindow ile gizlemek gibi Explorer'ın haberi olmayan yöntemler kullanılmaz.
/// </para>
/// </summary>
internal static class DesktopIcons
{
    private const int CmdToggleDesktopIcons = 0x7402;
    private const uint TimeoutMs = 1500;

    /// <summary>Simgeler görünür mü? Masaüstü bulunamazsa null.</summary>
    public static bool? AreVisible()
    {
        IntPtr listView = FindListView(out _);
        return listView == IntPtr.Zero ? null : IsWindowVisible(listView);
    }

    /// <summary>
    /// İstenen duruma getirir (zaten öyleyse dokunmaz). Explorer yanıt vermezse en fazla
    /// ~1,5 sn bekler; UI iş parçacığından değil arka plandan çağrılmalıdır.
    /// </summary>
    /// <returns>Komut gönderildiyse veya zaten istenen durumdaysa true.</returns>
    public static bool SetVisible(bool visible)
    {
        IntPtr listView = FindListView(out IntPtr defView);
        if (listView == IntPtr.Zero) return false;
        if (IsWindowVisible(listView) == visible) return true;

        IntPtr sent = SendMessageTimeout(defView, WM_COMMAND, (IntPtr)CmdToggleDesktopIcons, IntPtr.Zero,
            SMTO_ABORTIFHUNG, TimeoutMs, out _);
        return sent != IntPtr.Zero;
    }

    private static IntPtr FindListView(out IntPtr defView)
    {
        defView = IntPtr.Zero;
        IntPtr host = DesktopShell.FindDesktopHost();
        if (host == IntPtr.Zero) return IntPtr.Zero;

        defView = FindWindowEx(host, IntPtr.Zero, "SHELLDLL_DefView", null);
        return defView == IntPtr.Zero ? IntPtr.Zero : FindWindowEx(defView, IntPtr.Zero, "SysListView32", null);
    }
}

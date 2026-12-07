using System.Windows.Automation;
using static DeskFence.Native.NativeMethods;

namespace DeskFence.Native;

/// <summary>
/// Bir ekran noktasının gerçekten BOŞ masaüstü (duvar kağıdı) olup olmadığını belirler.
/// Şüpheli her durumda false döner: yanlışlıkla gizlemek, gizlememekten çok daha kötüdür.
/// </summary>
internal static class DesktopHitTest
{
    /// <param name="x">Fiziksel ekran X koordinatı.</param>
    /// <param name="y">Fiziksel ekran Y koordinatı.</param>
    public static bool IsEmptyDesktop(int x, int y)
    {
        IntPtr hwnd = WindowFromPoint(new POINT { X = x, Y = y });
        if (hwnd == IntPtr.Zero) return false;

        // 1) Noktadaki pencerenin kök penceresi masaüstü olmalı. Bir uygulama penceresi, bir
        //    açılır menü, görev çubuğu veya bir Fence kutusu üstündeyse kök başka bir sınıftır.
        IntPtr root = GetAncestor(hwnd, GA_ROOT);
        if (root == IntPtr.Zero) return false;
        if (GetClassName(root) is not ("Progman" or "WorkerW")) return false;

        // 2) Kendi süreç pencerelerimiz asla masaüstü sayılmaz (ek güvence).
        GetWindowThreadProcessId(root, out uint pid);
        if (pid == (uint)Environment.ProcessId) return false;

        // 3) Noktadaki alt pencerenin sınıfı.
        return GetClassName(hwnd) switch
        {
            // Simgeler gizliyken (veya duvar kağıdı katmanında) doğrudan bunlar isabet alır.
            "Progman" or "WorkerW" or "SHELLDLL_DefView" => true,

            // Simge listesi: boş alan mı yoksa bir simgenin/etiketinin üstü mü?
            "SysListView32" => !IsOverDesktopIcon(x, y),

            // Simge yeniden adlandırma kutusu vb.
            _ => false,
        };
    }

    /// <summary>
    /// Masaüstü ListView'inde noktanın bir simgeye denk gelip gelmediğini UI Otomasyonu ile sorar
    /// (Explorer'a enjeksiyon veya süreçler arası bellek okuma gerekmez). Belirsizse "simge var" der.
    /// </summary>
    private static bool IsOverDesktopIcon(int x, int y)
    {
        try
        {
            AutomationElement? element = AutomationElement.FromPoint(new System.Windows.Point(x, y));
            for (int depth = 0; element is not null && depth < 4; depth++)
            {
                ControlType type = element.Current.ControlType;
                if (type == ControlType.ListItem) return true;  // Simge (veya etiketi)
                if (type == ControlType.List) return false;     // Listenin kendisi = boş alan
                element = TreeWalker.ControlViewWalker.GetParent(element);
            }
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException
                                       or System.Runtime.InteropServices.COMException)
        {
            // Explorer meşgul/yeniden başlıyor: güvenli tarafta kal.
        }
        return true;
    }
}

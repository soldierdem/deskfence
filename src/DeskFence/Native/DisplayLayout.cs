using System.Runtime.InteropServices;
using static DeskFence.Native.ShellTrayNativeMethods;

namespace DeskFence.Native;

/// <summary>Bir monitörün fiziksel piksel cinsinden sınırları, çalışma alanı ve ölçeği.</summary>
internal sealed record MonitorDetails(NativeMethods.RECT Bounds, NativeMethods.RECT Work, uint Dpi, bool IsPrimary)
{
    public int Width => Bounds.Right - Bounds.Left;
    public int Height => Bounds.Bottom - Bounds.Top;
    public int ScalePercent => (int)Math.Round(Dpi * 100.0 / 96);
}

/// <summary>
/// Bağlı monitörleri okur. "İmza", monitör sayısı + her monitörün konumu, çözünürlüğü ve ölçeğinden oluşur;
/// aynı ekran düzenine dönüldüğünde o düzene ait yerleşimi bulmak için kullanılır.
/// </summary>
internal static class DisplayLayout
{
    private const int MDT_EFFECTIVE_DPI = 0;

    public static IReadOnlyList<MonitorDetails> GetMonitors()
    {
        var list = new List<MonitorDetails>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr monitor, IntPtr _, ref NativeMethods.RECT _, IntPtr _) =>
        {
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfo(monitor, ref info))
            {
                uint dpi = GetDpiForMonitor(monitor, MDT_EFFECTIVE_DPI, out uint x, out _) == 0 ? x : 96;
                list.Add(new MonitorDetails(info.rcMonitor, info.rcWork, dpi, (info.dwFlags & MONITORINFOF_PRIMARY) != 0));
            }
            return true;
        }, IntPtr.Zero);

        // Sıra sabit olsun: birincil önce, sonra soldan sağa / yukarıdan aşağı.
        return list.OrderByDescending(m => m.IsPrimary).ThenBy(m => m.Bounds.Left).ThenBy(m => m.Bounds.Top).ToList();
    }

    /// <summary>Ekran düzeninin kimliği, ör. "2560x1440@144+0+0|1920x1080@96+2560+0".</summary>
    public static string Signature(IReadOnlyList<MonitorDetails> monitors) =>
        string.Join("|", monitors.Select(m => $"{m.Width}x{m.Height}@{m.Dpi}{Sign(m.Bounds.Left)}{Sign(m.Bounds.Top)}"));

    public static string CurrentSignature() => Signature(GetMonitors());

    /// <summary>Kullanıcıya gösterilecek kısa açıklama: "2 monitör: 2560×1440 (%150), 1920×1080 (%100)".</summary>
    public static string Describe(IReadOnlyList<MonitorDetails> monitors) =>
        (monitors.Count == 1 ? "1 monitör: " : $"{monitors.Count} monitör: ")
        + string.Join(", ", monitors.Select(m => $"{m.Width}×{m.Height} (%{m.ScalePercent})"));

    /// <summary>İmzadan açıklama üretir (kayıtlı yedeklerin listesinde).</summary>
    public static string DescribeSignature(string? signature)
    {
        if (string.IsNullOrEmpty(signature)) return "bilinmeyen ekran düzeni";
        var parts = signature.Split('|', StringSplitOptions.RemoveEmptyEntries);
        var items = parts.Select(p =>
        {
            int at = p.IndexOf('@');
            if (at < 0) return p;
            string size = p[..at].Replace('x', '×');
            string rest = p[(at + 1)..];
            int end = rest.IndexOfAny(new[] { '+', '-' });
            int dpi = int.TryParse(end < 0 ? rest : rest[..end], out int d) ? d : 96;
            return $"{size} (%{(int)Math.Round(dpi * 100.0 / 96)})";
        });
        return (parts.Length == 1 ? "1 monitör: " : $"{parts.Length} monitör: ") + string.Join(", ", items);
    }

    /// <summary>Dikdörtgenin en çok örtüştüğü monitörün ölçeği (DPI / 96).</summary>
    public static double ScaleAt(NativeMethods.RECT r)
    {
        IntPtr monitor = MonitorFromRect(ref r, MONITOR_DEFAULTTONEAREST);
        if (monitor != IntPtr.Zero && GetDpiForMonitor(monitor, MDT_EFFECTIVE_DPI, out uint x, out _) == 0 && x > 0)
            return x / 96.0;
        return 1.0;
    }

    private static string Sign(int v) => v < 0 ? v.ToString() : "+" + v;
}

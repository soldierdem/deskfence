using System.Runtime.InteropServices;
using System.Windows.Media;
using DeskFence.Models;
using static DeskFence.Native.NativeMethods;

namespace DeskFence.Native;

/// <summary>DWM tabanlı görsel efektler: bulanık cam, yuvarlak köşe, Aero Peek muafiyeti.</summary>
internal static class WindowEffects
{
    public static bool IsWindows11 { get; } = Environment.OSVersion.Version.Build >= 22000;

    /// <summary>
    /// Ayarlar &gt; Kişiselleştirme &gt; Renkler &gt; "Saydamlık efektleri" açık mı?
    /// Kapalıyken Windows akrilik/blur'u düz renge çevirir; o durumda koyu saydam moda düşmek gerekir.
    /// </summary>
    public static bool IsSystemTransparencyEnabled()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("EnableTransparency") is not int value || value != 0;
        }
        catch (System.Security.SecurityException)
        {
            return true;
        }
    }

    /// <summary>
    /// Pencere çerçevesi özellikleri: Win11'de DWM ile pürüzsüz yuvarlak köşe + ince kenarlık,
    /// tüm sürümlerde Aero Peek (masaüstüne göz at) sırasında gizlenmeme.
    /// </summary>
    public static void ApplyFrame(IntPtr hwnd, Color border)
    {
        int on = 1;
        DwmSetWindowAttribute(hwnd, DWMWA_EXCLUDED_FROM_PEEK, ref on, sizeof(int));
        DwmSetWindowAttribute(hwnd, DWMWA_TRANSITIONS_FORCEDISABLED, ref on, sizeof(int));

        if (IsWindows11)
        {
            int corner = DWMWCP_ROUND;
            DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));

            int colorRef = border.R | (border.G << 8) | (border.B << 16); // COLORREF = 0x00BBGGRR
            DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref colorRef, sizeof(int));
        }
    }

    /// <summary>
    /// Win10'da DWM köşe yuvarlama olmadığı için pencere bölgesini yuvarlatır (bulanıklık da kırpılır).
    /// Win11'de hiçbir şey yapmaz. Her boyut değişiminde çağrılmalı.
    /// </summary>
    /// <summary>Win11 DWM çerçeve çizgisini gösterir/gizler (görünürlük modlarında kutu kaybolurken).</summary>
    public static void SetBorderVisible(IntPtr hwnd, bool visible, Color border)
    {
        if (!IsWindows11) return;
        const int DWMWA_COLOR_NONE = unchecked((int)0xFFFFFFFE);
        int colorRef = visible ? border.R | (border.G << 8) | (border.B << 16) : DWMWA_COLOR_NONE;
        DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref colorRef, sizeof(int));
    }

    public static void ApplyRoundRegion(IntPtr hwnd, int radiusPx)
    {
        if (IsWindows11 || !GetWindowRect(hwnd, out RECT r)) return;

        IntPtr rgn = CreateRoundRectRgn(0, 0, r.Width + 1, r.Height + 1, radiusPx * 2, radiusPx * 2);
        if (SetWindowRgn(hwnd, rgn, true) == 0)
        {
            // Başarısızsa bölgenin sahipliği bizde kalır; sızıntı olmasın.
            DeleteObject(rgn);
        }
    }

    /// <summary>Arka plan malzemesini uygular. Başarısız olursa false döner (çağıran fallback'e geçebilir).</summary>
    /// <param name="tint">Akrilik ton rengi; alfa kanalı tonun yoğunluğudur (akrilikte ton DWM tarafından çizilir).</param>
    public static bool SetBackdrop(IntPtr hwnd, BackdropMode mode, Color tint)
    {
        // Akrilik alfa=0 iken bazı sürümlerde bozulduğundan en az 1.
        uint alpha = Math.Max((uint)tint.A, 1u);

        var accent = new AccentPolicy
        {
            AccentState = mode switch
            {
                BackdropMode.Acrylic => AccentState.EnableAcrylicBlurBehind,
                BackdropMode.Blur => AccentState.EnableBlurBehind,
                _ => AccentState.Disabled,
            },
            AccentFlags = 2,
            GradientColor = (alpha << 24) | ((uint)tint.B << 16) | ((uint)tint.G << 8) | tint.R,
        };

        int size = Marshal.SizeOf<AccentPolicy>();
        IntPtr ptr = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(accent, ptr, false);
            var data = new WindowCompositionAttributeData
            {
                Attribute = WCA_ACCENT_POLICY,
                Data = ptr,
                SizeOfData = size,
            };
            return SetWindowCompositionAttribute(hwnd, ref data) != 0;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr hObject);
}

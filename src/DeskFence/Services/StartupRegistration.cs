using System.IO;
using Microsoft.Win32;

namespace DeskFence.Services;

/// <summary>
/// "Windows ile başlat": HKCU\Software\Microsoft\Windows\CurrentVersion\Run altında "DeskFence" değeri.
/// Yalnızca geçerli kullanıcıyı etkiler, yönetici izni gerekmez. Doğruluğun kaynağı kayıt defteridir;
/// ayrıca layout.json'a yazılmaz (kullanıcı Görev Yöneticisi'nden kapatırsa da doğru görünür).
/// </summary>
internal static class StartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "DeskFence";

    /// <summary>Çalışan EXE'nin tırnaklı yolu (tek dosya yayında da gerçek EXE yolu).</summary>
    public static string Command => $"\"{Environment.ProcessPath}\"";

    /// <summary>Kayıt var ve bu EXE'yi gösteriyor mu?</summary>
    public static bool IsEnabled()
    {
        string? value = ReadValue();
        return value is not null && PathsEqual(value, Command);
    }

    /// <summary>Kayıt var ama başka bir yolu gösteriyor (EXE taşınmış/yeniden yayımlanmış).</summary>
    public static bool PointsElsewhere()
    {
        string? value = ReadValue();
        return value is not null && !PathsEqual(value, Command);
    }

    public static bool SetEnabled(bool enabled)
    {
        try
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
            if (enabled)
                key.SetValue(ValueName, Command, RegistryValueKind.String);
            else
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            Logger.Info(enabled ? $"Windows ile başlat: açık ({Command})" : "Windows ile başlat: kapalı");
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            Logger.Error("Başlangıç kaydı değiştirilemedi.", ex);
            return false;
        }
    }

    private static string? ReadValue()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) as string;
        }
        catch (System.Security.SecurityException)
        {
            return null;
        }
    }

    private static bool PathsEqual(string a, string b) =>
        string.Equals(a.Trim().Trim('"'), b.Trim().Trim('"'), StringComparison.OrdinalIgnoreCase);
}

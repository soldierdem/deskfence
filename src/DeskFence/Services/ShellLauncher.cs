using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;

namespace DeskFence.Services;

/// <summary>Dosya/klasör/kısayolları Windows'un varsayılan davranışıyla (çift tık gibi) açar.</summary>
public static class ShellLauncher
{
    private const int ERROR_CANCELLED = 1223;

    public static void Open(IEnumerable<string> paths)
    {
        foreach (string path in paths)
            _ = OpenAsync(path);
    }

    private static async Task OpenAsync(string path)
    {
        try
        {
            // ShellExecute bazen yavaş (ağ yolu, ilk kez açılan uygulama); UI'yi bekletme.
            // .NET, MTA iş parçacığından çağrıldığında ShellExecuteEx'i kendi STA iş parçacığında çalıştırır.
            await Task.Run(() =>
            {
                if (DesktopService.IsVirtualShellPath(path))
                {
                    using Process? _ = Process.Start(new ProcessStartInfo("explorer.exe", path) { UseShellExecute = true });
                    return;
                }

                var psi = new ProcessStartInfo(path) { UseShellExecute = true };

                // Doğrudan .exe'lerde çalışma klasörü kendi klasörü olsun (kısayollar kendi ayarını kullanır).
                if (string.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase))
                    psi.WorkingDirectory = Path.GetDirectoryName(path) ?? string.Empty;

                using Process? __ = Process.Start(psi);
            });
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ERROR_CANCELLED)
        {
            // Kullanıcı UAC / "Birlikte aç" penceresini iptal etti.
        }
        catch (Exception ex)
        {
            Logger.Error($"Açılamadı: {path}", ex);
            MessageBox.Show($"\"{Path.GetFileName(path)}\" açılamadı.\n\n{ex.Message}", "DeskFence",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}

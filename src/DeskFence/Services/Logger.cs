using System.IO;

namespace DeskFence.Services;

/// <summary>Basit dosya günlüğü: %AppData%\DeskFence\deskfence.log</summary>
public static class Logger
{
    private const long MaxBytes = 1024 * 1024; // Aşılınca deskfence.log.old'a döndürülür.
    private static readonly object Gate = new();
    private static readonly string LogPath = Path.Combine(LayoutPersistence.AppDataFolder, "deskfence.log");

    public static void Info(string message) => Write("INFO", message);

    public static void Error(string message, Exception? ex = null) =>
        Write("ERROR", ex is null ? message : $"{message}{Environment.NewLine}{ex}");

    private static void Write(string level, string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(LayoutPersistence.AppDataFolder);
                var info = new FileInfo(LogPath);
                if (info.Exists && info.Length > MaxBytes)
                    File.Move(LogPath, LogPath + ".old", overwrite: true);
                File.AppendAllText(LogPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}{Environment.NewLine}");
            }
        }
        catch
        {
            // Günlük yazılamaması uygulamayı düşürmemeli.
        }
    }
}

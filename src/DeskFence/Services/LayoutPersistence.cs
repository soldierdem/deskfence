using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using DeskFence.Models;

namespace DeskFence.Services;

/// <summary>
/// Kutu yerleşimini %AppData%\DeskFence\layout.json dosyasına atomik olarak yazar ve geri yükler.
/// Faz 1-2'deki config.json varsa ilk açılışta otomatik taşınır.
/// </summary>
public sealed class LayoutPersistence
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public LayoutPersistence(string? layoutPath = null)
    {
        LayoutPath = layoutPath ?? Path.Combine(AppDataFolder, "layout.json");
    }

    public static string AppDataFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DeskFence");

    public string LayoutPath { get; }

    private string LegacyConfigPath => Path.Combine(Path.GetDirectoryName(LayoutPath)!, "config.json");

    public LayoutData Load()
    {
        string source = File.Exists(LayoutPath) ? LayoutPath
                      : File.Exists(LegacyConfigPath) ? LegacyConfigPath
                      : string.Empty;
        if (source.Length == 0)
            return new LayoutData();

        try
        {
            var data = JsonSerializer.Deserialize<LayoutData>(File.ReadAllText(source), JsonOptions) ?? new LayoutData();
            Normalize(data);

            if (source == LegacyConfigPath)
            {
                // Eski biçimi yeni dosyaya yaz, eskisini sakla ama bir daha okuma.
                Save(data);
                File.Move(LegacyConfigPath, LegacyConfigPath + ".migrated", overwrite: true);
                Logger.Info("config.json, layout.json'a taşındı.");
            }
            return data;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // Bozuk dosyayı kaybetmemek için yedekle, varsayılanlarla devam et.
            TryBackupCorrupt(source);
            Logger.Error($"{Path.GetFileName(source)} okunamadı, varsayılanlar kullanılıyor.", ex);
            return new LayoutData();
        }
    }

    /// <summary>
    /// Atomik kayıt: önce geçici dosyaya yazılır, sonra File.Replace (Win32 ReplaceFile) ile
    /// tek adımda yer değiştirilir. Yazma sırasında çökme/elektrik kesintisi yarım dosya bırakmaz.
    /// </summary>
    public void Save(LayoutData data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(LayoutPath)!);
        data.SchemaVersion = LayoutData.CurrentSchemaVersion;

        string tmp = LayoutPath + ".tmp";
        using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, data, JsonOptions);
            stream.Flush(flushToDisk: true);
        }

        if (File.Exists(LayoutPath))
            File.Replace(tmp, LayoutPath, destinationBackupFileName: null, ignoreMetadataErrors: true);
        else
            File.Move(tmp, LayoutPath);
    }

    /// <summary>Elle düzenlenmiş/eski dosyalardaki eksik veya hatalı değerleri onarır.</summary>
    private static void Normalize(LayoutData data)
    {
        data.Settings ??= new AppSettings();
        data.Fences ??= new List<FenceConfig>();
        foreach (FenceConfig f in data.Fences)
        {
            f.ItemPaths ??= new List<string>();
            f.Rules ??= new List<SortRule>();
            f.Rules.RemoveAll(r => r is null || string.IsNullOrWhiteSpace(r.Value));
            if (f.IsFolderPortal && string.IsNullOrWhiteSpace(f.PortalPath))
                f.IsFolderPortal = false; // Bozuk kayıt: normal kutu olarak aç.
            if (f.IsFolderPortal)
            {
                f.ItemPaths.Clear(); // Portal masaüstü öğesi tutmaz.
                f.Rules.Clear();
            }
            f.Title = string.IsNullOrWhiteSpace(f.Title) ? "Kutu" : f.Title;
            if (f.FontSize is < 8 or > 24) f.FontSize = 12;
            if (f.Id == Guid.Empty) f.Id = Guid.NewGuid();
        }
    }

    private static void TryBackupCorrupt(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Copy(path, path + $".corrupt-{DateTime.Now:yyyyMMddHHmmss}", overwrite: true);
        }
        catch
        {
            // Yedekleme en iyi çaba ile yapılır.
        }
    }
}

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

    /// <summary>Geçerli yerleşim ve ayarları taşınabilir bir yedek dosyasına dışa aktarır.</summary>
    public void ExportTo(string destinationPath, LayoutData data)
    {
        data.SchemaVersion = LayoutData.CurrentSchemaVersion;
        string? dir = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        string tmp = destinationPath + ".tmp";
        using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, data, JsonOptions);
            stream.Flush(flushToDisk: true);
        }
        if (File.Exists(destinationPath))
            File.Replace(tmp, destinationPath, destinationBackupFileName: null, ignoreMetadataErrors: true);
        else
            File.Move(tmp, destinationPath);
    }

    /// <summary>Dışa aktarılmış bir yedek dosyasını doğrular ve normalize ederek okur. Geçersizse istisna fırlatır.</summary>
    public LayoutData ImportFrom(string sourcePath)
    {
        var data = JsonSerializer.Deserialize<LayoutData>(File.ReadAllText(sourcePath), JsonOptions)
            ?? throw new JsonException("Yedek dosyası boş veya geçersiz.");
        Normalize(data);
        return data;
    }

    /// <summary>Elle düzenlenmiş/eski dosyalardaki eksik veya hatalı değerleri onarır.</summary>
    private static void Normalize(LayoutData data)
    {
        data.Settings ??= new AppSettings();
        data.Settings.ChameleonOpacity = double.IsFinite(data.Settings.ChameleonOpacity)
            ? Math.Clamp(data.Settings.ChameleonOpacity, 0.1, 0.6)
            : 0.3;
        data.Settings.PeekHotKey ??= string.Empty;
        data.Fences ??= new List<FenceConfig>();
        data.PageNames ??= new List<string>();

        var seenFenceIds = new HashSet<Guid>();
        int maxPage = 0;
        foreach (FenceConfig f in data.Fences)
        {
            NormalizeBucket(f, "Kutu");
            if (!seenFenceIds.Add(f.Id))
                f.Id = Guid.NewGuid();
            if (f.FontSize is < 8 or > 24) f.FontSize = 12;
            if (f.IconSize is < 24 or > 72) f.IconSize = 48;
            if (f.PageIndex < 0) f.PageIndex = 0;
            if (f.PageIndex > maxPage) maxPage = f.PageIndex;

            f.Tabs ??= new List<FenceTabConfig>();
            f.Tabs.RemoveAll(t => t is null);
            foreach (FenceTabConfig tab in f.Tabs)
                NormalizeBucket(tab, "Sekme");

            if (f.Tabs.Count == 1)
            {
                // Tek sekme kalmışsa normal tek sekmeli kutuya indirge.
                f.CollapseIfSingleTab();
            }
            else if (f.Tabs.Count >= 2)
            {
                f.ActiveTabIndex = Math.Clamp(f.ActiveTabIndex, 0, f.Tabs.Count - 1);
                // Sekmeliyken kök alanlarda kalıntı varsa ilk uygun sekmeye koruyarak aktar ve temizle.
                if (f.ItemPaths.Count > 0)
                {
                    FenceTabConfig? firstNormal = f.Tabs.FirstOrDefault(t => !t.IsFolderPortal);
                    if (firstNormal is not null)
                    {
                        foreach (string p in f.ItemPaths)
                        {
                            if (!firstNormal.ItemPaths.Any(x => string.Equals(x, p, StringComparison.OrdinalIgnoreCase)))
                                firstNormal.ItemPaths.Add(p);
                        }
                    }
                    f.ItemPaths.Clear();
                }
                f.IsFolderPortal = false;
                f.PortalPath = null;
                f.Rules.Clear();
            }
            else
            {
                f.ActiveTabIndex = 0;
            }
        }

        // Sayfa adları listesi en az (maxPage + 1) ve en az 1 elemanlı olmalı.
        for (int i = 0; i < data.PageNames.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(data.PageNames[i]))
                data.PageNames[i] = $"Sayfa {i + 1}";
        }
        int neededPages = Math.Max(1, maxPage + 1);
        while (data.PageNames.Count < neededPages)
            data.PageNames.Add($"Sayfa {data.PageNames.Count + 1}");

        data.CurrentPageIndex = Math.Clamp(data.CurrentPageIndex, 0, data.PageNames.Count - 1);
    }

    private static void NormalizeBucket(IFenceBucket b, string defaultTitle)
    {
        b.ItemPaths ??= new List<string>();
        b.Rules ??= new List<SortRule>();
        b.Rules.RemoveAll(r => r is null || string.IsNullOrWhiteSpace(r.Value));
        if (b.IsFolderPortal && string.IsNullOrWhiteSpace(b.PortalPath))
            b.IsFolderPortal = false; // Bozuk kayıt: normal kutu/sekme olarak aç.
        if (b.IsFolderPortal)
        {
            b.ItemPaths.Clear(); // Portal masaüstü öğesi tutmaz.
            b.Rules.Clear();
        }
        b.Title = string.IsNullOrWhiteSpace(b.Title) ? defaultTitle : b.Title;
        if (b.Id == Guid.Empty) b.Id = Guid.NewGuid();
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

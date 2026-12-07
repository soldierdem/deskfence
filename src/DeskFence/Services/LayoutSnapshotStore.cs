using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using DeskFence.Models;

namespace DeskFence.Services;

/// <summary>Bir kutunun yedeklenen konumu/boyutu (WPF DIP).</summary>
public sealed class FenceGeometry
{
    public Guid Id { get; set; }
    public double Left { get; set; }
    public double Top { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public bool IsRolledUp { get; set; }
}

/// <summary>
/// Yerleşim yedeği: belirli bir ekran düzenindeki kutu konumları. Yalnızca konum/boyut saklanır;
/// geri yüklemede öğe atamaları, kurallar ve görünüm ayarları değişmez (masaüstü o arada değişmiş olabilir).
/// </summary>
public sealed class LayoutSnapshot
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;

    /// <summary>Otomatik yedek: her ekran düzeni için bir tane tutulur ve kayıtla güncellenir.</summary>
    public bool IsAutomatic { get; set; }

    public string DisplaySignature { get; set; } = string.Empty;
    public string DisplayDescription { get; set; } = string.Empty;
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public List<FenceGeometry> Fences { get; set; } = new();
}

/// <summary>
/// %AppData%\DeskFence\snapshots.json: el ile alınan yedekler + ekran düzeni başına otomatik yedek.
/// Kayıt atomiktir (geçici dosya + File.Replace).
/// </summary>
public sealed class LayoutSnapshotStore
{
    private const int MaxAutomatic = 12;
    private const int MaxManual = 30;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _path;
    private List<LayoutSnapshot> _snapshots;

    public LayoutSnapshotStore(string? path = null)
    {
        _path = path ?? Path.Combine(LayoutPersistence.AppDataFolder, "snapshots.json");
        _snapshots = Load();
    }

    /// <summary>En yeni önce.</summary>
    public IReadOnlyList<LayoutSnapshot> All => _snapshots.OrderByDescending(s => s.CreatedUtc).ToList();

    public LayoutSnapshot? FindAutomatic(string signature) =>
        _snapshots.FirstOrDefault(s => s.IsAutomatic && s.DisplaySignature == signature);

    /// <summary>Elle yedek alır.</summary>
    public LayoutSnapshot AddManual(IEnumerable<FenceConfig> fences, string signature, string description)
    {
        var snapshot = new LayoutSnapshot
        {
            Name = $"{description} — {DateTime.Now:d MMM yyyy HH:mm}",
            DisplaySignature = signature,
            DisplayDescription = description,
            Fences = Capture(fences),
        };
        _snapshots.Add(snapshot);

        var manual = _snapshots.Where(s => !s.IsAutomatic).OrderByDescending(s => s.CreatedUtc).ToList();
        foreach (LayoutSnapshot old in manual.Skip(MaxManual))
            _snapshots.Remove(old);

        Save();
        return snapshot;
    }

    /// <summary>Bu ekran düzeninin otomatik yedeğini günceller (yoksa oluşturur).</summary>
    public void UpdateAutomatic(IEnumerable<FenceConfig> fences, string signature, string description)
    {
        LayoutSnapshot? auto = FindAutomatic(signature);
        List<FenceGeometry> geometry = Capture(fences);
        if (auto is not null && SameGeometry(auto.Fences, geometry))
            return; // Konumlar değişmedi (ör. yalnızca simge sırası değişti): diske yazma.

        if (auto is null)
        {
            auto = new LayoutSnapshot { IsAutomatic = true, DisplaySignature = signature };
            _snapshots.Add(auto);
        }
        auto.Name = $"Otomatik — {description}";
        auto.DisplayDescription = description;
        auto.CreatedUtc = DateTime.UtcNow;
        auto.Fences = geometry;

        var automatic = _snapshots.Where(s => s.IsAutomatic).OrderByDescending(s => s.CreatedUtc).ToList();
        foreach (LayoutSnapshot old in automatic.Skip(MaxAutomatic))
            _snapshots.Remove(old);

        Save();
    }

    public bool Delete(Guid id)
    {
        int removed = _snapshots.RemoveAll(s => s.Id == id);
        if (removed > 0) Save();
        return removed > 0;
    }

    private static bool SameGeometry(List<FenceGeometry> a, List<FenceGeometry> b) =>
        a.Count == b.Count && a.Zip(b).All(p => p.First.Id == p.Second.Id
            && p.First.Left == p.Second.Left && p.First.Top == p.Second.Top
            && p.First.Width == p.Second.Width && p.First.Height == p.Second.Height
            && p.First.IsRolledUp == p.Second.IsRolledUp);

    private static List<FenceGeometry> Capture(IEnumerable<FenceConfig> fences) =>
        fences.Select(f => new FenceGeometry
        {
            Id = f.Id,
            Left = Math.Round(f.Left, 1),
            Top = Math.Round(f.Top, 1),
            Width = Math.Round(f.Width, 1),
            Height = Math.Round(f.Height, 1),
            IsRolledUp = f.IsRolledUp,
        }).ToList();

    private List<LayoutSnapshot> Load()
    {
        try
        {
            if (!File.Exists(_path)) return new List<LayoutSnapshot>();
            return JsonSerializer.Deserialize<List<LayoutSnapshot>>(File.ReadAllText(_path), JsonOptions)
                   ?? new List<LayoutSnapshot>();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Logger.Error("snapshots.json okunamadı; yedek listesi boş başlıyor.", ex);
            try
            {
                File.Copy(_path, _path + $".bozuk-{DateTime.Now:yyyyMMdd-HHmmss}", overwrite: true);
            }
            catch (IOException)
            {
            }
            return new List<LayoutSnapshot>();
        }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            string tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_snapshots, JsonOptions));
            if (File.Exists(_path))
                File.Replace(tmp, _path, destinationBackupFileName: null);
            else
                File.Move(tmp, _path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Logger.Error("snapshots.json kaydedilemedi.", ex);
        }
    }
}

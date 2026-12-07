namespace DeskFence.Models;

/// <summary>
/// Tek bir fence'in kalıcı (JSON'a yazılan) durumu.
/// Konum/boyut değerleri WPF'in cihazdan bağımsız birimlerindedir (DIP).
/// </summary>
public sealed class FenceConfig
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Title { get; set; } = "Genel";

    public double Left { get; set; } = 100;
    public double Top { get; set; } = 100;
    public double Width { get; set; } = 360;
    public double Height { get; set; } = 240;

    /// <summary>Arka plan renk tonu, "#RRGGBB" biçiminde.</summary>
    public string BackgroundColor { get; set; } = "#1E1E1E";

    /// <summary>Arka plan tonunun opaklığı (0.0 - 1.0).</summary>
    public double Opacity { get; set; } = 0.6;

    /// <summary>Fence yalnızca başlık çubuğuna katlanmış mı (Faz 2).</summary>
    public bool IsRolledUp { get; set; }

    /// <summary>Kutu bir klasörü canlı gösteren "Klasör Portalı" mı? Portallarda ItemPaths ve kurallar kullanılmaz.</summary>
    public bool IsFolderPortal { get; set; }

    /// <summary>IsFolderPortal true ise portalın kök klasörü (alt klasörlere gezinilebilir, köke kadar geri dönülür).</summary>
    public string? PortalPath { get; set; }

    /// <summary>Portal içeriğinin sıralaması (klasör içeriği her zaman bu ölçüte göre gösterilir).</summary>
    public SortMode PortalSort { get; set; } = SortMode.Name;

    /// <summary>Otomatik sıralama kuralları (yalnızca normal kutularda), deneme sırasıyla.</summary>
    public List<SortRule> Rules { get; set; } = new();

    /// <summary>Simge etiketlerinin yazı boyutu (DIP).</summary>
    public double FontSize { get; set; } = 12;

    /// <summary>
    /// Bu kutudaki masaüstü öğelerinin tam yolları, GÖRÜNTÜLEME SIRASIYLA.
    /// Her masaüstü öğesi tam olarak bir kutuya aittir; hiçbir kutuya atanmamış yeni öğeler
    /// varsayılan kutunun sonuna eklenir.
    /// </summary>
    public List<string> ItemPaths { get; set; } = new();
}

using System.Text.Json.Serialization;

namespace DeskFence.Models;

/// <summary>
/// Masaüstü öğelerini veya bir Klasör Portalı'nı barındıran içerik birimi.
/// Tek sekmeli kutularda <see cref="FenceConfig"/> kendisi bu arayüzü uygular;
/// sekmeli kutularda her <see cref="FenceTabConfig"/> bağımsız bir içerik birimidir.
/// </summary>
public interface IFenceBucket
{
    Guid Id { get; set; }
    string Title { get; set; }
    bool IsFolderPortal { get; set; }
    string? PortalPath { get; set; }
    SortMode PortalSort { get; set; }
    List<SortRule> Rules { get; set; }
    List<string> ItemPaths { get; set; }
}

/// <summary>Sekmeli bir kutu içindeki tek bir sekmenin kalıcı durumu.</summary>
public sealed class FenceTabConfig : IFenceBucket
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Title { get; set; } = "Sekme";

    public bool IsFolderPortal { get; set; }

    public string? PortalPath { get; set; }

    public SortMode PortalSort { get; set; } = SortMode.Name;

    public List<SortRule> Rules { get; set; } = new();

    public List<string> ItemPaths { get; set; } = new();
}

/// <summary>
/// Tek bir fence'in kalıcı (JSON'a yazılan) durumu.
/// Konum/boyut değerleri WPF'in cihazdan bağımsız birimlerindedir (DIP).
/// </summary>
public sealed class FenceConfig : IFenceBucket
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

    /// <summary>Quick-Hide (boş masaüstüne çift tık) bu kutuyu gizlemez.</summary>
    public bool ExcludeFromQuickHide { get; set; }

    /// <summary>Görünürlük modu; null = Ayarlar'daki varsayılan mod.</summary>
    public FenceVisibilityMode? VisibilityMode { get; set; }

    /// <summary>İçerik görünüm biçimi: Izgara (Grid) veya Liste (List).</summary>
    public FenceViewMode ViewMode { get; set; } = FenceViewMode.Grid;

    /// <summary>Izgara görünümündeki simge boyutu (DIP: 32, 48 veya 64).</summary>
    public int IconSize { get; set; } = 48;

    /// <summary>Başlık çubuğu görünürlüğü; null = Ayarlar'daki varsayılan.</summary>
    public TitleVisibilityMode? TitleVisibility { get; set; }

    /// <summary>Başlık metni hizalaması (Sol / Orta / Sağ).</summary>
    public TitleAlignmentMode TitleAlignment { get; set; } = TitleAlignmentMode.Center;

    /// <summary>Bu kutu özel olarak Gizlilik Modu'nda mı (içeriği bulanık/gizli)?</summary>
    public bool IsPrivate { get; set; }

    /// <summary>Masaüstü sayfası dizini (0 = Sayfa 1). Eski layout.json dosyalarında yoksa 0 gelir.</summary>
    public int PageIndex { get; set; }

    /// <summary>
    /// Sekmeli kutularda tüm sekmeler (en az 2). Boşsa kutu tek sekmelidir ve kendi alanları kullanılır.
    /// </summary>
    public List<FenceTabConfig> Tabs { get; set; } = new();

    /// <summary>Sekmeli kutuda etkin sekmenin dizini.</summary>
    public int ActiveTabIndex { get; set; }

    /// <summary>
    /// Bu kutudaki masaüstü öğelerinin tam yolları, GÖRÜNTÜLEME SIRASIYLA.
    /// Her masaüstü öğesi tam olarak bir kutuya aittir; hiçbir kutuya atanmamış yeni öğeler
    /// varsayılan kutunun sonuna eklenir.
    /// </summary>
    public List<string> ItemPaths { get; set; } = new();

    /// <summary>Kutu birden fazla sekmeye sahip mi?</summary>
    [JsonIgnore]
    public bool IsTabbed => Tabs.Count > 0;

    /// <summary>Şu anda bu kutuda görüntülenen etkin içerik birimi.</summary>
    [JsonIgnore]
    public IFenceBucket ActiveBucket =>
        Tabs.Count > 0 ? Tabs[Math.Clamp(ActiveTabIndex, 0, Tabs.Count - 1)] : this;

    /// <summary>Bu kutudaki tüm içerik birimleri (tek sekmeliyse kendisi, sekmeliyse tüm sekmeler).</summary>
    [JsonIgnore]
    public IEnumerable<IFenceBucket> AllBuckets =>
        Tabs.Count > 0 ? Tabs : new IFenceBucket[] { this };

    /// <summary>Bu kutudaki portal olmayan (masaüstü öğesi tutan) içerik birimleri.</summary>
    [JsonIgnore]
    public IEnumerable<IFenceBucket> NormalBuckets =>
        AllBuckets.Where(b => !b.IsFolderPortal);

    /// <summary>
    /// Tek sekmeli kutuyu sekmeli hâle yükseltir (ilk sekme mevcut içeriği devralır, Id korunur).
    /// Zaten sekmeliyse bir şey yapmaz.
    /// </summary>
    public void EnsureTabbed()
    {
        if (Tabs.Count > 0) return;

        var first = new FenceTabConfig
        {
            Id = Id, // Varsayılan kutu kimliği (DefaultFenceId) bozulmasın.
            Title = Title,
            IsFolderPortal = IsFolderPortal,
            PortalPath = PortalPath,
            PortalSort = PortalSort,
            Rules = Rules,
            ItemPaths = ItemPaths,
        };
        Tabs.Add(first);
        ActiveTabIndex = 0;

        // Kök alanları temizle: sekmeliyken tek gerçek kaynak Tabs listesidir.
        IsFolderPortal = false;
        PortalPath = null;
        Rules = new List<SortRule>();
        ItemPaths = new List<string>();
    }

    /// <summary>
    /// Yalnızca 1 sekme kaldıysa onu tekrar kutunun kök alanlarına geri taşır (tek sekmeli görünüme döner).
    /// </summary>
    public void CollapseIfSingleTab()
    {
        if (Tabs.Count != 1) return;

        FenceTabConfig only = Tabs[0];
        Title = only.Title;
        IsFolderPortal = only.IsFolderPortal;
        PortalPath = only.PortalPath;
        PortalSort = only.PortalSort;
        Rules = only.Rules;
        ItemPaths = only.ItemPaths;
        Tabs.Clear();
        ActiveTabIndex = 0;
    }
}

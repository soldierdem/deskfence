namespace DeskFence.Models;

/// <summary>Arka plan malzemesi.</summary>
public enum BackdropMode
{
    /// <summary>Windows 10/11 akrilik bulanıklık (en güzel, bazı sistemlerde sürüklerken takılabilir).</summary>
    Acrylic,

    /// <summary>Klasik bulanıklık (daha hafif).</summary>
    Blur,

    /// <summary>Bulanıklık yok: yalnızca yarı saydam koyu arka plan (en hafif fallback).</summary>
    Transparent
}

/// <summary>Bir kutudaki simgeleri tek seferlik sıralama ölçütü.</summary>
public enum SortMode
{
    /// <summary>Önce klasörler, sonra doğal ad sırası.</summary>
    Name,

    /// <summary>Son değişiklik tarihi, en yeni önce.</summary>
    Date,

    /// <summary>Önce klasörler, sonra uzantıya ve ada göre.</summary>
    Type
}

/// <summary>Fare kutunun dışındayken kutunun nasıl göründüğü.</summary>
public enum FenceVisibilityMode
{
    /// <summary>Her zaman aynı opaklık.</summary>
    Normal,

    /// <summary>Fare dışarıdayken arka plan ve başlık kaybolur, yalnızca simgeler görünür.</summary>
    HoverReveal,

    /// <summary>Fare dışarıdayken kutunun tamamı (simgeler dahil) düşük opaklığa iner.</summary>
    Chameleon
}

/// <summary>Boş masaüstünde sürükleyerek kutu çizmenin tetikleyicisi.</summary>
public enum DragCreateTrigger
{
    Off,

    /// <summary>Sağ tuş basılıyken sürükle (sürüklemeden sağ tık = Windows menüsü).</summary>
    RightDrag,

    /// <summary>Alt basılıyken sol tuşla sürükle.</summary>
    AltLeftDrag
}

/// <summary>Kutu içindeki öğelerin görünüm düzeni.</summary>
public enum FenceViewMode
{
    /// <summary>Klasik simge ızgarası.</summary>
    Grid,

    /// <summary>Sıkı yatay liste satırları (özellikle Klasör Portalları için ideal).</summary>
    List
}

/// <summary>Kutu başlık çubuğunun görünürlük davranışı.</summary>
public enum TitleVisibilityMode
{
    /// <summary>Her zaman görünür.</summary>
    Always,

    /// <summary>Yalnızca fare kutunun üzerindeyken görünür.</summary>
    OnHover,

    /// <summary>Başlık metni ve şeridi gizli (kutu üst kenardan yine taşınabilir).</summary>
    Hidden
}

/// <summary>Kutu başlık metninin yatay hizalaması.</summary>
public enum TitleAlignmentMode
{
    Left,
    Center,
    Right
}

/// <summary>Kutuların köşe yuvarlatma biçimi.</summary>
public enum CornerStyle
{
    Rounded,
    SmallRounded,
    Sharp
}

/// <summary>Uygulama geneli ayarlar.</summary>
public sealed class AppSettings
{
    public BackdropMode Backdrop { get; set; } = BackdropMode.Acrylic;

    /// <summary>
    /// true ise sürükleme/boyutlandırma sırasında akrilik geçici olarak klasik
    /// bulanıklığa düşürülür (akrilik kaynaklı takılmayı önler).
    /// </summary>
    public bool ReduceBlurWhileDragging { get; set; } = true;

    /// <summary>Boş masaüstüne çift tıklayınca tüm kutuları gizle/göster.</summary>
    public bool QuickHideEnabled { get; set; } = true;

    /// <summary>Windows'un kendi masaüstü simgelerini gizle (kutulardaki kopyalarla çakışmasın).</summary>
    public bool HideDesktopIcons { get; set; }

    /// <summary>Uygulama kapanırken, DeskFence'in gizlediği Windows simgelerini geri göster.</summary>
    public bool RestoreDesktopIconsOnExit { get; set; } = true;

    /// <summary>
    /// Windows simgelerini DeskFence mi gizledi? (Kullanıcı kendisi gizlediyse çıkışta açmayız.)
    /// Çökme sonrası bir sonraki açılışta da doğru geri yükleme yapılabilsin diye kalıcıdır.
    /// </summary>
    public bool DesktopIconsHiddenByDeskFence { get; set; }

    /// <summary>Kutular kilitli: başlıktan taşınamaz, kenarlardan boyutlandırılamaz (içerik kullanılabilir).</summary>
    public bool LockFences { get; set; }

    /// <summary>Taşırken/boyutlandırırken ekran ve diğer kutuların kenarlarına mıknatısla yapış.</summary>
    public bool SnapEnabled { get; set; } = true;

    /// <summary>Yapışma mesafesi (DIP; ekran ölçeğine göre piksele çevrilir).</summary>
    public int SnapDistance { get; set; } = 10;

    /// <summary>Ekran düzeni (monitör sayısı/çözünürlük/ölçek) değişince o düzene ait son yerleşimi geri yükle.</summary>
    public bool AutoRestoreLayoutPerDisplay { get; set; } = true;

    /// <summary>
    /// WPF çizimi için GPU kullan. Kapalıyken (varsayılan) yazılım çizimi: kutular küçük ve çoğunlukla
    /// durağan olduğundan fark edilmez, ama GPU sürücüsü işleme yüklenmez (~80 MB daha az bellek,
    /// ~1500 daha az tutamaç). Akrilik/bulanıklığı DWM yapar; bu ayardan etkilenmez. Yeniden başlatınca geçerli.
    /// </summary>
    public bool HardwareAcceleration { get; set; }

    /// <summary>Kutu kendi modunu seçmemişse kullanılan görünürlük modu.</summary>
    public FenceVisibilityMode DefaultVisibilityMode { get; set; } = FenceVisibilityMode.Normal;

    /// <summary>Bukalemun modunda fare dışarıdayken kutunun opaklığı (0,1–0,6).</summary>
    public double ChameleonOpacity { get; set; } = 0.3;

    /// <summary>Peek kısayolu ("Alt+Oem3" biçiminde; boş = kısayol yok). Oem3: Esc'nin altındaki tuş.</summary>
    public string PeekHotKey { get; set; } = "Alt+Oem3";

    /// <summary>Boş masaüstünde sürükleyerek kutu çizme.</summary>
    public DragCreateTrigger DragCreateTrigger { get; set; } = DragCreateTrigger.RightDrag;

    /// <summary>Masaüstünde Alt+Sol/Sağ Ok ve Alt+Fare Tekerleği ile sayfalar arası geçiş.</summary>
    public bool PageSwitchEnabled { get; set; } = true;

    /// <summary>Gizlilik modu: ekran paylaşımı/yayın için tüm kutu içeriklerini bulanıklaştırır.</summary>
    public bool PrivacyMode { get; set; }

    /// <summary>Kutu ekranın üst kenarına sürüklendiğinde otomatik katlansın (Roll-up).</summary>
    public bool AutoRollUpAtEdge { get; set; }

    /// <summary>Tüm kutular için köşe yuvarlatma biçimi.</summary>
    public CornerStyle CornerStyle { get; set; } = CornerStyle.Rounded;

    /// <summary>Kutu kendi başlık modunu seçmemişse kullanılan başlık görünürlüğü.</summary>
    public TitleVisibilityMode DefaultTitleVisibility { get; set; } = TitleVisibilityMode.Always;
}

/// <summary>layout.json dosyasının kök nesnesi.</summary>
public sealed class LayoutData
{
    public const int CurrentSchemaVersion = 4;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    public AppSettings Settings { get; set; } = new();

    /// <summary>
    /// Varsayılan kutu (veya sekme): yeni masaüstü öğeleri buraya eklenir, silinen kutuların öğeleri buraya taşınır.
    /// Geçersizse listedeki ilk normal kutu/sekme varsayılan sayılır.
    /// </summary>
    public Guid? DefaultFenceId { get; set; }

    /// <summary>Bu yerleşimin kaydedildiği ekran düzeni (bkz. DisplayLayout.Signature).</summary>
    public string? DisplaySignature { get; set; }

    /// <summary>Masaüstü sayfalarının adları (dizin = PageIndex). Eski dosyalarda yoksa ["Sayfa 1"] oluşturulur.</summary>
    public List<string> PageNames { get; set; } = new();

    /// <summary>Son etkin masaüstü sayfası dizini.</summary>
    public int CurrentPageIndex { get; set; }

    public List<FenceConfig> Fences { get; set; } = new();
}

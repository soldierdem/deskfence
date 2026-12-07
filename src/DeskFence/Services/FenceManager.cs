using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using DeskFence.Models;
using DeskFence.Native;
using DeskFence.ViewModels;
using DeskFence.Views;

namespace DeskFence.Services;

/// <summary>
/// Birden fazla kutunun (FenceWindow) yaşam döngüsünü ve hangi masaüstü öğesinin hangi kutuda
/// olduğunu yönetir. Her değişiklik debounce edilerek layout.json'a atomik olarak yazılır.
/// <para>
/// Değişmez kural: masaüstündeki her öğe tam olarak bir kutunun <see cref="FenceConfig.ItemPaths"/>
/// listesindedir ve o listedeki sıra görüntüleme sırasıdır. Yeni öğeler varsayılan kutuya eklenir.
/// </para>
/// </summary>
public sealed class FenceManager : IDisposable
{
    private static readonly TimeSpan SaveDelay = TimeSpan.FromMilliseconds(500);

    private readonly LayoutPersistence _persistence;
    private readonly LayoutData _layout;
    private readonly Dictionary<Guid, FenceWindow> _windows = new();
    private readonly DesktopWatcher _watcher = new();
    private readonly DispatcherTimer _saveTimer;
    private readonly ShellWorker _shell = new("DeskFence.Shell");

    // Portal taramaları ayrı iş parçacığında: yavaş bir ağ klasörü masaüstü ikonlarını bekletmesin.
    private readonly ShellWorker _portalShell = new("DeskFence.PortalShell");
    private readonly DesktopService _desktop;
    private readonly IconService _icons;
    private readonly QuickHideService _quickHide;

    // Yeniden taramalarda aynı nesneler korunur: ikonlar tekrar yüklenmez, seçim kaybolmaz.
    private readonly Dictionary<string, DesktopItemViewModel> _items = new(StringComparer.OrdinalIgnoreCase);

    // Kopyalanması/taşınması süren dosyalar: henüz diskte yoklar ama kutu atamaları silinmemeli.
    private readonly HashSet<string> _pendingImports = new(StringComparer.OrdinalIgnoreCase);

    private IReadOnlyList<DesktopItem> _snapshot = Array.Empty<DesktopItem>();
    private bool _hasSnapshot;
    private bool _shuttingDown;
    private bool _quickHidden;

    // Faz 6: tepsi, ekran düzeni, yedekler, ayarlar penceresi
    private readonly LayoutSnapshotStore _snapshots = new();
    private readonly DispatcherTimer _displayTimer;
    private TrayIcon? _tray;
    private ContextMenu? _trayMenu;
    private SettingsWindow? _settingsWindow;
    private string _displaySignature = string.Empty;
    private string _displayDescription = string.Empty;

    public FenceManager(LayoutPersistence persistence)
    {
        _persistence = persistence;
        _layout = persistence.Load();
        _saveTimer = new DispatcherTimer { Interval = SaveDelay };
        _saveTimer.Tick += (_, _) => SaveNow();
        _desktop = new DesktopService(_shell);
        _icons = new IconService(_shell);
        _quickHide = new QuickHideService(Application.Current.Dispatcher);
        _quickHide.Triggered += (_, _) => ToggleQuickHide();

        // Ekran değişikliği olayları art arda gelir (monitör takılırken birkaç kez): sakinleşince bir kez işle.
        _displayTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        _displayTimer.Tick += (_, _) =>
        {
            _displayTimer.Stop();
            OnDisplayLayoutSettled();
        };
    }

    public AppSettings Settings => _layout.Settings;

    public int FenceCount => _windows.Count;

    /// <summary>
    /// Simge sağ tık menüsünü kuran sağlayıcılar, sırayla. Windows'un gerçek kabuk menüsü (IContextMenu)
    /// gibi ek komutlar buraya yeni bir <see cref="IItemCommandProvider"/> eklenerek getirilebilir.
    /// </summary>
    public List<IItemCommandProvider> ItemCommandProviders { get; } = new() { new BuiltInItemCommands() };

    /// <summary>Masaüstü öğelerini tutan (portal olmayan) kutular, layout sırasıyla.</summary>
    private IEnumerable<FenceConfig> NormalFences => _layout.Fences.Where(f => !f.IsFolderPortal);

    public bool IsShuttingDown => _shuttingDown;

    /// <summary>Kutular Quick-Hide ile gizli mi?</summary>
    public bool IsQuickHidden => _quickHidden;

    /// <summary>Varsayılan kutu: yeni öğeler buraya gelir, silinen kutuların öğeleri buraya taşınır.</summary>
    public FenceConfig? DefaultFence =>
        NormalFences.FirstOrDefault(f => f.Id == _layout.DefaultFenceId) ?? NormalFences.FirstOrDefault();

    public bool IsDefault(FenceConfig fence) => DefaultFence == fence;

    // ================================================================== Başlatma / kapatma

    public void Start()
    {
        // Pencereler açılmadan önce: çizim modu süreç genelidir.
        RenderOptions.ProcessRenderMode = Settings.HardwareAcceleration ? RenderMode.Default : RenderMode.SoftwareOnly;

        if (!NormalFences.Any())
        {
            Rect work = SystemParameters.WorkArea;
            var first = new FenceConfig
            {
                Title = "Masaüstü",
                Left = work.Left + 40,
                Top = work.Top + 40,
                Width = 420,
                Height = 300,
            };
            _layout.Fences.Add(first);
            _layout.DefaultFenceId = first.Id;
            RequestSave();
        }

        // Son kayıt başka bir ekran düzenindeyse ve bu düzenin otomatik yedeği varsa o yerleşimle aç.
        RefreshDisplayInfo();
        if (Settings.AutoRestoreLayoutPerDisplay
            && _layout.DisplaySignature is string lastSignature && lastSignature != _displaySignature
            && _snapshots.FindAutomatic(_displaySignature) is LayoutSnapshot forThisDisplay)
        {
            ApplyGeometryToConfigs(forThisDisplay);
            Logger.Info($"Ekran düzeni değişmiş; bu düzenin yerleşimi geri yüklendi: {_displayDescription}");
        }

        foreach (FenceConfig fence in _layout.Fences)
        {
            EnsureOnScreen(fence);
            Open(fence);
        }

        _watcher.DesktopActivated += OnDesktopActivated;
        _watcher.OwnWindowMinimizing += OnOwnWindowMinimizing;
        _watcher.Start();

        // "Saydamlık efektleri" vb. değişince arka planı yeniden uygula.
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

        // Monitör takıldı/çıkarıldı, çözünürlük veya ölçek değişti.
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

        // Masaüstü öğeleri: ilk tarama + canlı izleme.
        _desktop.Changed += OnDesktopChanged;
        _desktop.ItemRenamed += OnDesktopItemRenamed;
        _desktop.StartWatching();
        _ = _desktop.RefreshAsync();

        _quickHide.SetEnabled(Settings.QuickHideEnabled);
        _ = ApplyDesktopIconsAsync();

        CreateTrayIcon();

        // Pencereler gerçekten yerleştikten sonra fiziksel ekran sınırlarına göre bir kez daha denetle.
        Application.Current.Dispatcher.InvokeAsync(() => EnsureAllVisible(save: false), DispatcherPriority.ApplicationIdle);

        // Açılış (simge yükleme, kabuk) bittikten sonra bir kez bellek kırp.
        MemoryTrimmer.TrimSoon(TimeSpan.FromSeconds(8));

        Logger.Info($"Başlatıldı. {_windows.Count} kutu, arka plan: {Settings.Backdrop}.");
    }

    /// <summary>Oturum kapanırken (logoff/kapatma) çağrılır: kaydet, pencerelerin kapanmasına izin ver.</summary>
    public void PrepareForSessionEnd()
    {
        if (!_shuttingDown)
            RestoreDesktopIconsIfNeeded();
        _shuttingDown = true;
        SaveNow();
    }

    public void Exit()
    {
        RestoreDesktopIconsIfNeeded();
        _shuttingDown = true;
        SaveNow();
        foreach (FenceWindow w in _windows.Values.ToList())
            w.CloseIntentionally();
        Application.Current.Shutdown();
    }

    public void Dispose()
    {
        MemoryTrimmer.Cancel();
        _quickHide.Dispose();
        _displayTimer.Stop();
        _tray?.Dispose();
        _tray = null;
        Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _desktop.Changed -= OnDesktopChanged;
        _desktop.ItemRenamed -= OnDesktopItemRenamed;
        _desktop.Dispose();
        _shell.Dispose();
        _portalShell.Dispose();
        _watcher.Dispose();
        _saveTimer.Stop();
    }

    // ================================================================== Kutu işlemleri

    /// <summary>Yeni kutu oluşturur (verilen kutunun yakınına) ve başlığını düzenleme moduna alır.</summary>
    public void CreateFence(FenceWindow? near = null)
    {
        if (_quickHidden)
            ToggleQuickHide(); // Gizliyken yeni kutu açılırsa diğerleri de görünsün.

        Rect work = SystemParameters.WorkArea;
        var fence = new FenceConfig
        {
            Title = "Yeni Kutu",
            BackgroundColor = near?.Config.BackgroundColor ?? "#1E1E1E",
            Opacity = near?.Config.Opacity ?? 0.6,
            FontSize = near?.Config.FontSize ?? 12,
        };

        PlaceNear(fence, near);
        _layout.Fences.Add(fence);
        FenceWindow window = Open(fence);
        RequestSave();
        window.BeginRenameWhenReady();
    }

    /// <summary>Yeni kutuyu verilen kutunun sağına (sığmıyorsa biraz kaydırarak üstüne) yerleştirir.</summary>
    private void PlaceNear(FenceConfig fence, FenceWindow? near)
    {
        Rect work = SystemParameters.WorkArea;
        if (near is not null)
        {
            double right = near.Left + near.ActualWidth + 16;
            bool fitsRight = right + fence.Width <= work.Right;
            fence.Left = fitsRight ? right : near.Left + 32;
            fence.Top = fitsRight ? near.Top : near.Top + 32;
        }
        else
        {
            double offset = 30 * (_windows.Count % 8);
            fence.Left = work.Left + 80 + offset;
            fence.Top = work.Top + 80 + offset;
        }
        EnsureOnScreen(fence);
    }

    // ================================================================== Klasör Portalı

    /// <summary>Klasör seçtirir ve o klasörü canlı gösteren yeni bir portal kutusu açar.</summary>
    public async void CreateFolderPortal(FenceWindow? near = null)
    {
        string? folder = DialogHost.PickFolder(near, "Klasör Portalı için klasör seçin", DefaultPortalFolder());
        if (folder is null) return;

        if (_quickHidden)
            ToggleQuickHide();

        string fallbackTitle = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)) is { Length: > 0 } n ? n : folder;
        var fence = new FenceConfig
        {
            Title = fallbackTitle,
            IsFolderPortal = true,
            PortalPath = folder,
            Width = 420,
            Height = 300,
            BackgroundColor = near?.Config.BackgroundColor ?? "#1E1E1E",
            Opacity = near?.Config.Opacity ?? 0.6,
            FontSize = near?.Config.FontSize ?? 12,
        };
        PlaceNear(fence, near);
        _layout.Fences.Add(fence);
        FenceWindow window = Open(fence);
        RequestSave();
        Logger.Info($"Klasör portalı oluşturuldu: {folder}");

        // Shell'in yerelleştirilmiş adı ("Downloads" yerine "İndirilenler").
        try
        {
            string title = await _portalShell.InvokeAsync(() => DesktopService.GetShellDisplayName(folder));
            if (fence.Title == fallbackTitle && title.Length > 0)
            {
                fence.Title = title;
                window.RefreshTitle();
                RequestSave();
            }
        }
        catch (TaskCanceledException)
        {
        }
    }

    /// <summary>Portalın kök klasörünü değiştirir (başlık eski klasörün adıysa o da güncellenir).</summary>
    public async void ChangePortalFolder(FenceWindow window)
    {
        FenceConfig fence = window.Config;
        if (!fence.IsFolderPortal) return;

        string? folder = DialogHost.PickFolder(window, "Portal için yeni klasör seçin", fence.PortalPath);
        if (folder is null) return;

        string? oldPath = fence.PortalPath;
        fence.PortalPath = folder;
        window.ResetPortal();
        RequestSave();

        try
        {
            string oldName = oldPath is null ? string.Empty : await _portalShell.InvokeAsync(() => DesktopService.GetShellDisplayName(oldPath));
            string oldLeaf = oldPath is null ? string.Empty : Path.GetFileName(Path.TrimEndingDirectorySeparator(oldPath));
            if (fence.Title == oldName || fence.Title == oldLeaf)
            {
                fence.Title = await _portalShell.InvokeAsync(() => DesktopService.GetShellDisplayName(folder));
                window.RefreshTitle();
                RequestSave();
            }
        }
        catch (TaskCanceledException)
        {
        }
    }

    /// <summary>Portal penceresi için içerik kaynağı (pencere sahiplenir ve kapanınca Dispose eder).</summary>
    internal FolderPortalSource CreatePortalSource(FenceConfig fence) =>
        new(fence.PortalPath!, fence.PortalSort, _portalShell, _icons, Application.Current.Dispatcher);

    /// <summary>
    /// Portala bırakılan öğeleri portalın geçerli klasörüne kopyalar/taşır ya da kısayol oluşturur
    /// (Explorer'daki bir klasöre bırakmakla aynı). Zaten o klasörde olanlar ve klasörün kendisi/üstleri atlanır.
    /// </summary>
    public async void HandlePortalDrop(string folder, IReadOnlyList<string> paths, ImportMode mode)
    {
        var sources = paths.Where(p => !IsDirectChildOf(p, folder) && !IsSameOrAncestor(p, folder)).ToList();
        if (sources.Count == 0) return;

        IReadOnlyList<string> destinations = FileImportService.PlanDestinations(sources, folder, mode);
        try
        {
            await FileImportService.RunAsync(sources, destinations, mode);
            Logger.Info($"{sources.Count} öğe portala bırakıldı ({mode}) → {folder}");
        }
        catch (Exception ex)
        {
            Logger.Error("Portala bırakılan öğeler aktarılamadı.", ex);
            MessageBox.Show($"Öğeler klasöre aktarılamadı.\n\n{ex.Message}", "DeskFence",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>Bırakılan yolların hepsi zaten bu klasörün doğrudan içinde mi?</summary>
    public static bool AreAllInFolder(IEnumerable<string> paths, string folder) => paths.All(p => IsDirectChildOf(p, folder));

    private static bool IsDirectChildOf(string path, string folder) =>
        string.Equals(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(path)),
            Path.TrimEndingDirectorySeparator(folder), StringComparison.OrdinalIgnoreCase);

    /// <summary>Klasör kendi içine/alt klasörüne taşınamaz.</summary>
    private static bool IsSameOrAncestor(string path, string folder)
    {
        string p = Path.TrimEndingDirectorySeparator(path);
        string f = Path.TrimEndingDirectorySeparator(folder);
        return string.Equals(p, f, StringComparison.OrdinalIgnoreCase)
            || f.StartsWith(p + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private static string? DefaultPortalFolder()
    {
        string downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        return Directory.Exists(downloads) ? downloads : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    }

    // ================================================================== Sıralama kuralları

    /// <summary>Herhangi bir kutuda en az bir kural var mı?</summary>
    public bool HasAnyRules => NormalFences.Any(f => f.Rules.Count > 0);

    public void SetRules(FenceConfig fence, IReadOnlyList<SortRule> rules)
    {
        if (fence.IsFolderPortal) return;
        fence.Rules = rules.Where(r => !string.IsNullOrWhiteSpace(r.Value)).Select(r => r.Clone()).ToList();
        RequestSave();
        Logger.Info($"'{fence.Title}' kuralları güncellendi: {fence.Rules.Count} kural.");
    }

    /// <summary>
    /// Tüm masaüstü öğelerine kuralları uygular. Bulunduğu kutunun bir kuralına zaten uyan öğe yerinde kalır;
    /// diğerleri kuralı uyan ilk kutuya (layout sırasıyla) taşınır. Hiçbir kurala uymayan öğeye dokunulmaz.
    /// </summary>
    /// <returns>Taşınan öğe sayısı.</returns>
    public int ApplyRulesNow()
    {
        if (!_hasSnapshot) return 0;

        List<FenceConfig> fences = NormalFences.ToList();
        int moved = 0;
        foreach (DesktopItem item in _snapshot)
        {
            FenceConfig? current = fences.FirstOrDefault(f => ContainsPath(f.ItemPaths, item.FullPath));
            if (current is not null && SortRuleEngine.AnyMatches(current, item.FullPath, item.IsFolder))
                continue;

            FenceConfig? target = SortRuleEngine.FindTarget(fences, item.FullPath, item.IsFolder);
            if (target is null || target == current) continue;

            current?.ItemPaths.RemoveAll(p => string.Equals(p, item.FullPath, StringComparison.OrdinalIgnoreCase));
            target.ItemPaths.Add(item.FullPath);
            moved++;
        }

        if (moved > 0)
        {
            DistributeItems();
            RequestSave();
        }
        Logger.Info($"Kurallar uygulandı: {moved} öğe taşındı.");
        return moved;
    }

    public void RenameFence(FenceConfig fence, string title)
    {
        title = title.Trim();
        if (title.Length == 0 || title == fence.Title) return;
        fence.Title = title;
        RequestSave();
    }

    /// <summary>Kutuyu siler; içindeki simgeler kaybolmaz, varsayılan kutunun sonuna taşınır.</summary>
    public void DeleteFence(FenceWindow window)
    {
        FenceConfig doomed = window.Config;
        if (!CanDelete(doomed)) return;

        if (doomed.IsFolderPortal)
        {
            // Portal yalnızca bir görünümdür: klasöre ve dosyalara dokunulmaz.
            _layout.Fences.Remove(doomed);
            window.CloseIntentionally();
            RequestSave();
            return;
        }

        if (IsDefault(doomed))
            _layout.DefaultFenceId = _layout.Fences.First(f => f != doomed).Id;

        FenceConfig target = DefaultFence!;
        foreach (string path in doomed.ItemPaths)
        {
            if (!ContainsPath(target.ItemPaths, path))
                target.ItemPaths.Add(path);
        }

        _layout.Fences.Remove(doomed);
        window.CloseIntentionally();
        DistributeItems();
        RequestSave();
    }

    /// <summary>
    /// Silinebilir mi? Son normal kutu silinemez (masaüstü öğelerinin bir yeri olmalı ve
    /// uygulamaya erişim kalmalı); portallar her zaman silinebilir.
    /// </summary>
    public bool CanDelete(FenceConfig fence) => fence.IsFolderPortal || NormalFences.Count() > 1;

    public void SetDefaultFence(FenceConfig fence)
    {
        if (fence.IsFolderPortal) return;
        _layout.DefaultFenceId = fence.Id;
        RequestSave();
    }

    public void SetBackdrop(BackdropMode mode)
    {
        Settings.Backdrop = mode;
        foreach (FenceWindow w in _windows.Values)
            w.ApplyBackdrop();
        RequestSave();
    }

    /// <summary>Kutudaki simgeleri bir kez sıralar (sonrasında elle yeniden düzenlenebilir).</summary>
    public void SortFence(FenceConfig fence, SortMode mode)
    {
        Comparison<DesktopItem> compare = mode switch
        {
            SortMode.Date => DesktopService.CompareByDate,
            SortMode.Type => DesktopService.CompareByType,
            _ => DesktopService.CompareByName,
        };

        var present = fence.ItemPaths.Where(p => _items.ContainsKey(p)).Select(p => _items[p].Item).ToList();
        present.Sort(compare);
        var missing = fence.ItemPaths.Where(p => !_items.ContainsKey(p)); // Bekleyen içe aktarmalar sonda kalır.

        fence.ItemPaths = present.Select(i => i.FullPath).Concat(missing).ToList();
        DistributeItems();
        RequestSave();
    }

    // ================================================================== Quick-Hide

    /// <summary>Tüm kutuları solarak gizler / geri getirir (boş masaüstüne çift tık).</summary>
    public void ToggleQuickHide()
    {
        if (_shuttingDown) return;
        _quickHidden = !_quickHidden;
        foreach (FenceWindow w in _windows.Values)
        {
            if (_quickHidden) w.FadeOut();
            else w.FadeIn();
        }
        Logger.Info(_quickHidden ? "Quick-Hide: kutular gizlendi." : "Quick-Hide: kutular gösterildi.");
        UpdateTrayToolTip();
    }

    public void SetQuickHideEnabled(bool enabled)
    {
        Settings.QuickHideEnabled = enabled;
        _quickHide.SetEnabled(enabled);
        if (!enabled && _quickHidden)
            ToggleQuickHide(); // Kapatılırken gizli kalmasınlar.
        RequestSave();
    }

    // ================================================================== Windows masaüstü simgeleri

    public void SetHideDesktopIcons(bool hide)
    {
        Settings.HideDesktopIcons = hide;
        RequestSave();
        _ = ApplyDesktopIconsAsync();
    }

    public void SetRestoreDesktopIconsOnExit(bool restore)
    {
        Settings.RestoreDesktopIconsOnExit = restore;
        RequestSave();
    }

    /// <summary>Ayarı Explorer'a uygular (Explorer'ı bekletmemek için arka planda).</summary>
    private async Task ApplyDesktopIconsAsync()
    {
        bool hide = Settings.HideDesktopIcons;
        bool? visible = await Task.Run(DesktopIcons.AreVisible);
        if (visible is null) return;

        if (hide && visible == true)
        {
            if (await Task.Run(() => DesktopIcons.SetVisible(false)))
                Settings.DesktopIconsHiddenByDeskFence = true;
        }
        else if (!hide && visible == false)
        {
            // Ayar kapatıldı (veya önceki oturum gizli bırakıp çöktü): simgeleri geri göster.
            if (await Task.Run(() => DesktopIcons.SetVisible(true)))
                Settings.DesktopIconsHiddenByDeskFence = false;
        }
        RequestSave();
    }

    /// <summary>Çıkışta: kullanıcı istediyse ve simgeleri biz gizlediysek geri göster (kısa, zaman aşımlı).</summary>
    private void RestoreDesktopIconsIfNeeded()
    {
        if (!Settings.RestoreDesktopIconsOnExit || !Settings.DesktopIconsHiddenByDeskFence) return;
        try
        {
            if (DesktopIcons.SetVisible(true))
                Settings.DesktopIconsHiddenByDeskFence = false;
        }
        catch (Exception ex)
        {
            Logger.Error("Windows masaüstü simgeleri geri gösterilemedi.", ex);
        }
    }

    // ================================================================== Sürükle-bırak

    /// <summary>Bırakılan yolların tamamı zaten masaüstündeyse (kutular arası / masaüstünden) true.</summary>
    public bool AreAllOnDesktop(IEnumerable<string> paths) => paths.All(_desktop.IsDirectlyOnDesktop);

    public string UserDesktopFolder => _desktop.UserDesktopFolder;

    /// <summary>
    /// Bir kutuya bırakılan yolları işler.
    /// Masaüstündeki öğeler yalnızca bu kutuya taşınır (dosyaya dokunulmaz); dışarıdan gelenler
    /// masaüstüne kopyalanır/taşınır ya da kısayolları oluşturulur ve bu kutuda gösterilir.
    /// </summary>
    /// <param name="anchorPath">Öğeler bu yolun ÖNÜNE yerleşir; null ise sona.</param>
    public void HandleDrop(FenceConfig target, IReadOnlyList<string> paths, string? anchorPath, ImportMode externalMode)
    {
        var onDesktop = paths.Where(_desktop.IsDirectlyOnDesktop).ToList();
        var external = paths.Where(p => !_desktop.IsDirectlyOnDesktop(p)).ToList();

        if (onDesktop.Count > 0)
            PlaceItems(onDesktop, target, anchorPath);

        if (external.Count > 0)
            _ = ImportAsync(external, target, anchorPath, externalMode);
    }

    /// <summary>Yolları tüm kutulardan çıkarıp hedef kutuya, çapa öğesinin önüne yerleştirir.</summary>
    private void PlaceItems(IReadOnlyList<string> paths, FenceConfig target, string? anchorPath)
    {
        var moving = new HashSet<string>(paths, StringComparer.OrdinalIgnoreCase);

        // Çapa da taşınanlardan biriyse (ör. kendi yanına bırakma), ondan sonraki ilk sabit öğeyi bul.
        if (anchorPath is not null && moving.Contains(anchorPath))
        {
            int idx = IndexOfPath(target.ItemPaths, anchorPath);
            anchorPath = idx < 0 ? null : target.ItemPaths.Skip(idx + 1).FirstOrDefault(p => !moving.Contains(p));
        }

        foreach (FenceConfig fence in _layout.Fences)
            fence.ItemPaths.RemoveAll(moving.Contains);

        int insertAt = anchorPath is null ? -1 : IndexOfPath(target.ItemPaths, anchorPath);
        if (insertAt < 0) insertAt = target.ItemPaths.Count;
        target.ItemPaths.InsertRange(insertAt, paths);

        DistributeItems();
        RequestSave();
    }

    private async Task ImportAsync(IReadOnlyList<string> sources, FenceConfig target, string? anchorPath, ImportMode mode)
    {
        string desktop = _desktop.UserDesktopFolder;
        if (string.IsNullOrEmpty(desktop)) return;

        IReadOnlyList<string> destinations = FileImportService.PlanDestinations(sources, desktop, mode);

        // Hedef yolları şimdiden bu kutuya ata: dosya oluşunca doğru yerde belirir.
        foreach (string d in destinations)
            _pendingImports.Add(d);
        PlaceItems(destinations, target, anchorPath);

        try
        {
            await FileImportService.RunAsync(sources, destinations, mode);
            Logger.Info($"{sources.Count} öğe masaüstüne alındı ({mode}) → '{target.Title}'.");
        }
        catch (Exception ex)
        {
            Logger.Error("Bırakılan öğeler masaüstüne alınamadı.", ex);
            MessageBox.Show($"Bırakılan öğeler masaüstüne alınamadı.\n\n{ex.Message}", "DeskFence",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            // İptal/başarısızlıkta oluşmayan hedefler bir sonraki taramada atamalardan temizlenir.
            foreach (string d in destinations)
                _pendingImports.Remove(d);
            _ = _desktop.RefreshAsync();
        }
    }

    // ================================================================== Kaydetme

    /// <summary>Kaydetmeyi kısa süre erteler; art arda gelen değişiklikleri tek yazmada birleştirir.</summary>
    public void RequestSave()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    public void SaveNow()
    {
        _saveTimer.Stop();
        try
        {
            if (_displaySignature.Length > 0)
                _layout.DisplaySignature = _displaySignature;
            _persistence.Save(_layout);

            // Bu ekran düzeninin otomatik yerleşim yedeği (düzen değişip geri gelince kullanılır).
            if (_displaySignature.Length > 0)
                _snapshots.UpdateAutomatic(_layout.Fences, _displaySignature, _displayDescription);
        }
        catch (Exception ex)
        {
            Logger.Error("layout.json kaydedilemedi.", ex);
        }
    }

    // ================================================================== Masaüstü öğeleri

    /// <summary>Arka plandan gelen tarama sonucunu UI iş parçacığına aktarır.</summary>
    private void OnDesktopChanged(object? sender, IReadOnlyList<DesktopItem> items)
    {
        Application.Current?.Dispatcher.InvokeAsync(() => ApplySnapshot(items), DispatcherPriority.Background);
    }

    /// <summary>Yeniden adlandırılan öğe kutusunu ve sırasını korur.</summary>
    private void OnDesktopItemRenamed(object? sender, (string OldPath, string NewPath) e)
    {
        Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            FenceConfig? owner = null;
            foreach (FenceConfig fence in _layout.Fences)
            {
                int i = IndexOfPath(fence.ItemPaths, e.OldPath);
                if (i >= 0)
                {
                    fence.ItemPaths[i] = e.NewPath;
                    owner ??= fence;
                    RequestSave();
                }
            }

            // Görünüm modelini yeni yola taşı: ikon ve seçim korunur, simge yerinde kalır.
            if (!_items.ContainsKey(e.NewPath) && _items.Remove(e.OldPath, out DesktopItemViewModel? vm))
                _items[e.NewPath] = vm;

            // Uzantı değiştiyse (ör. indirme bitti: "rapor.pdf.crdownload" → "rapor.pdf") yeni öğe gibi
            // kuralları dene; bulunduğu kutunun bir kuralı zaten uyuyorsa yerinde kalır.
            if (owner is not null && !string.Equals(Path.GetExtension(e.OldPath), Path.GetExtension(e.NewPath),
                    StringComparison.OrdinalIgnoreCase))
            {
                bool isFolder = Directory.Exists(e.NewPath);
                if (!SortRuleEngine.AnyMatches(owner, e.NewPath, isFolder)
                    && SortRuleEngine.FindTarget(NormalFences, e.NewPath, isFolder) is FenceConfig target
                    && target != owner)
                {
                    owner.ItemPaths.RemoveAll(p => string.Equals(p, e.NewPath, StringComparison.OrdinalIgnoreCase));
                    target.ItemPaths.Add(e.NewPath);
                    Logger.Info($"Kural: '{Path.GetFileName(e.NewPath)}' → '{target.Title}' (uzantı değişti).");
                }
            }
            DistributeItems();
        });
    }

    private void ApplySnapshot(IReadOnlyList<DesktopItem> items)
    {
        if (_shuttingDown) return;
        _snapshot = items;
        _hasSnapshot = true;

        var alive = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (DesktopItem item in items)
        {
            alive.Add(item.FullPath);
            if (_items.TryGetValue(item.FullPath, out DesktopItemViewModel? vm))
            {
                if (vm.Update(item))
                    _ = LoadIconAsync(vm); // Dosya değişti (ör. kısayol ikonu): ikonu tazele.
            }
            else
            {
                vm = new DesktopItemViewModel(item);
                _items[item.FullPath] = vm;
                _ = LoadIconAsync(vm);
            }
        }

        foreach (string gone in _items.Keys.Where(k => !alive.Contains(k)).ToList())
            _items.Remove(gone);

        if (ReconcileAssignments(alive))
            RequestSave();

        DistributeItems();
    }

    /// <summary>
    /// Atamaları masaüstüyle eşitler: silinen öğeleri listelerden çıkarır, birden fazla kutuda
    /// görünenleri teke indirir, hiçbir kutuda olmayan yeni öğeleri varsayılan kutunun sonuna ekler.
    /// </summary>
    private bool ReconcileAssignments(HashSet<string> alive)
    {
        bool changed = false;
        var assigned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (FenceConfig fence in _layout.Fences)
        {
            int before = fence.ItemPaths.Count;
            fence.ItemPaths.RemoveAll(p =>
                (!alive.Contains(p) && !_pendingImports.Contains(p)) // Silinmiş
                || !assigned.Add(p));                                // Başka kutuda zaten var
            changed |= fence.ItemPaths.Count != before;
        }

        FenceConfig? fallback = DefaultFence;
        if (fallback is null) return changed;

        // Hiçbir kutuda olmayan (yeni) öğe: kuralı uyan ilk kutuya, yoksa varsayılan kutuya.
        // Açıkça bir kutuya bırakılanlar (bekleyen içe aktarmalar) zaten atanmış olduğundan kurallar onları ezmez.
        List<FenceConfig> normal = NormalFences.ToList();
        foreach (DesktopItem item in _snapshot)
        {
            if (assigned.Add(item.FullPath))
            {
                FenceConfig target = SortRuleEngine.FindTarget(normal, item.FullPath, item.IsFolder) ?? fallback;
                target.ItemPaths.Add(item.FullPath);
                if (target != fallback)
                    Logger.Info($"Kural: '{item.DisplayName}' → '{target.Title}'.");
                changed = true;
            }
        }
        return changed;
    }

    /// <summary>Her kutuya kendi ItemPaths sırasıyla öğelerini verir.</summary>
    private void DistributeItems()
    {
        if (!_hasSnapshot) return;

        foreach (FenceWindow window in _windows.Values)
        {
            if (window.Config.IsFolderPortal) continue; // Portal içeriğini kendi kaynağından alır.

            var list = new List<DesktopItemViewModel>(window.Config.ItemPaths.Count);
            foreach (string path in window.Config.ItemPaths)
            {
                if (_items.TryGetValue(path, out DesktopItemViewModel? vm))
                    list.Add(vm);
            }
            window.SetItems(list);
        }
    }

    private async Task LoadIconAsync(DesktopItemViewModel vm)
    {
        try
        {
            vm.Icon = await _icons.GetIconAsync(vm.FullPath); // Devamı UI iş parçacığında.
        }
        catch (TaskCanceledException)
        {
            // Kapatılıyor.
        }
        catch (Exception ex)
        {
            Logger.Error($"İkon yüklenemedi: {vm.FullPath}", ex);
        }
    }

    // ================================================================== Pencereler

    private FenceWindow Open(FenceConfig fence)
    {
        var window = new FenceWindow(fence, this);
        window.Closed += OnWindowClosed;
        _windows[fence.Id] = window;
        window.Show();
        DistributeItems();
        UpdateTrayToolTip();
        return window;
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        if (sender is not FenceWindow window) return;

        window.Closed -= OnWindowClosed;
        _windows.Remove(window.Config.Id);
        UpdateTrayToolTip();

        if (_shuttingDown || window.ClosedIntentionally) return;

        // Pencere bizim isteğimiz dışında yok edildi (ör. Explorer çöktü ve sahibi olan
        // masaüstü penceresi gitti). Explorer geri gelince yeniden aç.
        Logger.Info($"'{window.Config.Title}' beklenmedik şekilde kapandı; yeniden açılacak.");
        ScheduleReopen(window.Config, attempt: 0);
    }

    private void ScheduleReopen(FenceConfig fence, int attempt)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (_shuttingDown || _windows.ContainsKey(fence.Id) || !_layout.Fences.Contains(fence)) return;

            if (DesktopShell.FindDesktopHost() == IntPtr.Zero && attempt < 40)
            {
                ScheduleReopen(fence, attempt + 1); // Masaüstü henüz hazır değil.
                return;
            }
            Open(fence);
        };
        timer.Start();
    }

    /// <summary>
    /// Kaydedilen konum artık hiçbir ekranda görünmüyorsa (ör. ikinci monitör çıkarıldı)
    /// kutuyu birincil çalışma alanına çeker. Başlık çubuğunun bir kısmı görünüyorsa dokunmaz.
    /// </summary>
    private static void EnsureOnScreen(FenceConfig fence)
    {
        var virtualScreen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        var titleBar = new Rect(fence.Left, fence.Top, Math.Max(fence.Width, 1), 30);
        titleBar.Intersect(virtualScreen);
        if (!titleBar.IsEmpty && titleBar.Width >= 60) return;

        Rect work = SystemParameters.WorkArea;
        fence.Left = work.Left + 40;
        fence.Top = work.Top + 40;
    }

    private void OnDesktopActivated(object? sender, EventArgs e)
    {
        foreach (FenceWindow w in _windows.Values)
            w.EnsureVisibleOnDesktop();
    }

    private void OnOwnWindowMinimizing(object? sender, IntPtr hwnd)
    {
        foreach (FenceWindow w in _windows.Values)
        {
            if (w.Handle == hwnd)
            {
                // Küçültme animasyonu bitmeden geri getir.
                w.Dispatcher.InvokeAsync(w.EnsureVisibleOnDesktop, DispatcherPriority.Background);
                break;
            }
        }
    }

    private void OnUserPreferenceChanged(object? sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            foreach (FenceWindow w in _windows.Values)
                w.ApplyBackdrop();
        });
    }

    // ================================================================== Kilit ve yapışma

    public void SetLockFences(bool locked)
    {
        Settings.LockFences = locked;
        foreach (FenceWindow w in _windows.Values)
            w.ApplyLock();
        RequestSave();
        UpdateTrayToolTip();
        Logger.Info(locked ? "Kutular kilitlendi." : "Kutuların kilidi açıldı.");
    }

    public void SetSnap(bool enabled, int? distance = null)
    {
        Settings.SnapEnabled = enabled;
        if (distance is int d)
            Settings.SnapDistance = Math.Clamp(d, 2, 40);
        RequestSave();
    }

    /// <summary>
    /// Bir kutu taşınmaya/boyutlandırılmaya başlarken yapışma hedeflerini (fiziksel piksel) bir kez toplar:
    /// tüm monitör çalışma alanları ve görünen diğer kutular. Yapışma kapalıysa null.
    /// </summary>
    internal SnapContext? CreateSnapContext(FenceWindow self)
    {
        if (!Settings.SnapEnabled || self.Handle == IntPtr.Zero) return null;

        var areas = DisplayLayout.GetMonitors()
            .Select(m => new SnapRect(m.Work.Left, m.Work.Top, m.Work.Right, m.Work.Bottom))
            .ToList();
        var others = new List<SnapRect>();
        foreach (FenceWindow w in _windows.Values)
        {
            if (w == self || w.Handle == IntPtr.Zero || !w.IsVisible) continue;
            if (NativeMethods.GetWindowRect(w.Handle, out NativeMethods.RECT r))
                others.Add(new SnapRect(r.Left, r.Top, r.Right, r.Bottom));
        }

        uint dpi = ShellTrayNativeMethods.GetDpiForWindow(self.Handle);
        int tolerance = (int)Math.Round(Settings.SnapDistance * (dpi == 0 ? 1.0 : dpi / 96.0));
        return new SnapContext(areas, others, tolerance);
    }

    // ================================================================== Ekran düzeni ve yerleşim yedekleri

    /// <summary>Geçerli ekran düzeninin açıklaması (ayarlar penceresi için).</summary>
    public string CurrentDisplayDescription => _displayDescription;

    public string CurrentDisplaySignature => _displaySignature;

    public IReadOnlyList<LayoutSnapshot> Snapshots => _snapshots.All;

    public void SetAutoRestoreLayout(bool enabled)
    {
        Settings.AutoRestoreLayoutPerDisplay = enabled;
        RequestSave();
    }

    /// <summary>Geçerli yerleşimin elle yedeğini alır.</summary>
    public LayoutSnapshot TakeSnapshot()
    {
        SyncAllFromWindows();
        RefreshDisplayInfo();
        LayoutSnapshot snapshot = _snapshots.AddManual(_layout.Fences, _displaySignature, _displayDescription);
        Logger.Info($"Yerleşim yedeği alındı: {snapshot.Name}");
        return snapshot;
    }

    /// <summary>Bir yedeğin konumlarını uygular (öğeler/kurallar değişmez), ekran dışına taşanları içeri çeker.</summary>
    public int RestoreSnapshot(Guid id)
    {
        LayoutSnapshot? snapshot = _snapshots.All.FirstOrDefault(s => s.Id == id);
        if (snapshot is null) return 0;

        int applied = ApplyGeometryToWindows(snapshot);
        EnsureAllVisible(save: true);
        Logger.Info($"Yerleşim yedeği geri yüklendi: {snapshot.Name} ({applied} kutu)");
        return applied;
    }

    public bool DeleteSnapshot(Guid id) => _snapshots.Delete(id);

    private void RefreshDisplayInfo()
    {
        IReadOnlyList<MonitorDetails> monitors = DisplayLayout.GetMonitors();
        _displaySignature = DisplayLayout.Signature(monitors);
        _displayDescription = DisplayLayout.Describe(monitors);
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            _displayTimer.Stop();
            _displayTimer.Start();
        });
    }

    /// <summary>
    /// Ekran düzeni oturdu: düzen gerçekten değiştiyse eskisinin yerleşimini sakla, yenisinin yedeği varsa
    /// uygula; her durumda görünür alanın dışında kalan kutuları içeri çek ve gerçek konumları kaydet.
    /// </summary>
    private void OnDisplayLayoutSettled()
    {
        MemoryTrimmer.TrimSoon(TimeSpan.FromSeconds(5));
        if (_shuttingDown) return;

        string oldSignature = _displaySignature;
        string oldDescription = _displayDescription;
        RefreshDisplayInfo();

        if (_displaySignature != oldSignature)
        {
            // Config, kullanıcının eski düzende bıraktığı konumları tutar (Windows'un taşıması Config'e yazılmaz).
            if (oldSignature.Length > 0)
                _snapshots.UpdateAutomatic(_layout.Fences, oldSignature, oldDescription);

            Logger.Info($"Ekran düzeni değişti: {oldDescription} → {_displayDescription}");
            if (Settings.AutoRestoreLayoutPerDisplay && _snapshots.FindAutomatic(_displaySignature) is LayoutSnapshot snapshot)
            {
                int applied = ApplyGeometryToWindows(snapshot);
                Logger.Info($"Bu ekran düzeninin yerleşimi geri yüklendi ({applied} kutu).");
            }
        }

        EnsureAllVisible(save: true);
    }

    /// <summary>Her kutuyu fiziksel monitör sınırlarına göre denetler; başlığı erişilemeyenleri içeri çeker.</summary>
    private void EnsureAllVisible(bool save)
    {
        int moved = 0;
        foreach (FenceWindow w in _windows.Values)
        {
            if (w.EnsureWindowVisible())
                moved++;
        }
        if (moved > 0)
            Logger.Info($"{moved} kutu görünür alana çekildi.");

        if (save || moved > 0)
        {
            SyncAllFromWindows();
            RequestSave();
        }
    }

    private void SyncAllFromWindows()
    {
        foreach (FenceWindow w in _windows.Values)
            w.SyncConfigFromWindow();
    }

    private int ApplyGeometryToConfigs(LayoutSnapshot snapshot)
    {
        int applied = 0;
        foreach (FenceGeometry g in snapshot.Fences)
        {
            FenceConfig? fence = _layout.Fences.FirstOrDefault(f => f.Id == g.Id);
            if (fence is null) continue;
            fence.Left = g.Left;
            fence.Top = g.Top;
            fence.Width = g.Width;
            fence.Height = g.Height;
            applied++;
        }
        return applied;
    }

    private int ApplyGeometryToWindows(LayoutSnapshot snapshot)
    {
        int applied = 0;
        foreach (FenceGeometry g in snapshot.Fences)
        {
            if (_windows.TryGetValue(g.Id, out FenceWindow? w))
            {
                w.ApplyGeometry(g.Left, g.Top, g.Width, g.Height);
                applied++;
            }
        }
        return applied;
    }

    // ================================================================== Sistem tepsisi ve ayarlar

    private void CreateTrayIcon()
    {
        try
        {
            _tray = new TrayIcon("DeskFence");
            _tray.MenuRequested += (_, _) => ShowTrayMenu();
            _tray.DoubleClick += (_, _) => ToggleQuickHide();
            UpdateTrayToolTip();
        }
        catch (Exception ex)
        {
            Logger.Error("Bildirim alanı ikonu oluşturulamadı.", ex);
        }
    }

    private void UpdateTrayToolTip()
    {
        if (_tray is null) return;
        string state = _quickHidden ? " (gizli)" : string.Empty;
        string locked = Settings.LockFences ? " · kilitli" : string.Empty;
        _tray.ToolTip = $"DeskFence — {_windows.Count} kutu{state}{locked}";
    }

    private void ShowTrayMenu()
    {
        if (_tray is null || _shuttingDown) return;
        if (_trayMenu is { IsOpen: true }) return;

        var menu = new ContextMenu();
        menu.Items.Add(TrayItem("Yeni Kutu Oluştur", () => CreateFence()));
        menu.Items.Add(TrayItem("Yeni Klasör Portalı…", () => CreateFolderPortal()));
        menu.Items.Add(new Separator());
        menu.Items.Add(TrayItem(_quickHidden ? "Tümünü Göster" : "Tümünü Gizle", ToggleQuickHide, gesture: "Çift tık"));
        menu.Items.Add(TrayItem("Kutuları Kilitle", () => SetLockFences(!Settings.LockFences), isChecked: Settings.LockFences));
        menu.Items.Add(new Separator());
        menu.Items.Add(TrayItem("Ayarlar…", OpenSettings));
        bool autostart = StartupRegistration.IsEnabled();
        menu.Items.Add(TrayItem("Windows ile Başlat", () => SetStartWithWindows(!autostart), isChecked: autostart));
        menu.Items.Add(new Separator());
        menu.Items.Add(TrayItem("Çıkış", Exit));

        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
        menu.Closed += (_, _) =>
        {
            _tray?.MenuClosed();
            _trayMenu = null;
        };
        _trayMenu = menu;
        _tray.PrepareForMenu();
        menu.IsOpen = true;
    }

    private static MenuItem TrayItem(string header, Action action, bool? isChecked = null, string? gesture = null)
    {
        var item = new MenuItem
        {
            Header = header,
            IsCheckable = isChecked is not null,
            IsChecked = isChecked == true,
            InputGestureText = gesture ?? string.Empty,
        };
        // Menü kapandıktan sonra çalıştır (klasör seçme penceresi, yeniden adlandırma odağı vb.).
        item.Click += (_, _) => Application.Current.Dispatcher.InvokeAsync(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                Logger.Error($"Tepsi komutu çalıştırılamadı: {header}", ex);
            }
        }, DispatcherPriority.Input);
        return item;
    }

    /// <summary>"Windows ile başlat" kaydını değiştirir; başarısızsa kullanıcıya söyler.</summary>
    public bool SetStartWithWindows(bool enabled)
    {
        if (StartupRegistration.SetEnabled(enabled)) return true;
        MessageBox.Show("Başlangıç ayarı değiştirilemedi. Ayrıntılar günlük dosyasında.", "DeskFence",
            MessageBoxButton.OK, MessageBoxImage.Warning);
        return false;
    }

    /// <summary>Ayarlar penceresini açar (zaten açıksa öne getirir).</summary>
    public void OpenSettings()
    {
        if (_settingsWindow is not null)
        {
            if (_settingsWindow.WindowState == WindowState.Minimized)
                _settingsWindow.WindowState = WindowState.Normal;
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(this);
        _settingsWindow.Closed += (_, _) =>
        {
            _settingsWindow = null;
            MemoryTrimmer.TrimSoon(TimeSpan.FromSeconds(3));
        };
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    public void SetReduceBlurWhileDragging(bool enabled)
    {
        Settings.ReduceBlurWhileDragging = enabled;
        RequestSave();
    }

    /// <summary>Yeniden başlatınca geçerli olur (çizim modu süreç başında seçilir).</summary>
    public void SetHardwareAcceleration(bool enabled)
    {
        Settings.HardwareAcceleration = enabled;
        Logger.Info($"Donanım hızlandırma: {(enabled ? "açık" : "kapalı")} (yeniden başlatınca).");
        RequestSave();
    }

    /// <summary>Bu süreç şu anda GPU ile mi çiziyor?</summary>
    public bool IsHardwareRendering => RenderOptions.ProcessRenderMode != RenderMode.SoftwareOnly;

    // ================================================================== Yardımcılar

    private static int IndexOfPath(List<string> list, string path) =>
        list.FindIndex(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));

    private static bool ContainsPath(List<string> list, string path) => IndexOfPath(list, path) >= 0;
}

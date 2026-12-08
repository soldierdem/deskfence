using System.IO;
using System.Windows;
using System.Windows.Controls;
using DeskFence.Models;
using DeskFence.ViewModels;
using DeskFence.Views;

namespace DeskFence.Services;

/// <summary>
/// Masaüstü Sayfaları (Desktop Pages) ve Sekmeli Kutular (Tabbed Fences) yönetimi.
/// </summary>
public sealed partial class FenceManager
{
    private PageIndicatorWindow? _pageIndicator;

    // ================================================================== Masaüstü Sayfaları

    public int PageCount => Math.Max(1, _layout.PageNames.Count);

    public int CurrentPageIndex => Math.Clamp(_layout.CurrentPageIndex, 0, PageCount - 1);

    public IReadOnlyList<string> PageNames => _layout.PageNames;

    public string GetPageName(int index) =>
        index >= 0 && index < _layout.PageNames.Count && !string.IsNullOrWhiteSpace(_layout.PageNames[index])
            ? _layout.PageNames[index]
            : $"Sayfa {index + 1}";

    private void EnsurePagesInitialized()
    {
        if (_layout.PageNames.Count == 0)
            _layout.PageNames.Add("Sayfa 1");
        int maxPage = _layout.Fences.Count > 0 ? _layout.Fences.Max(f => Math.Max(0, f.PageIndex)) : 0;
        while (_layout.PageNames.Count <= maxPage)
            _layout.PageNames.Add($"Sayfa {_layout.PageNames.Count + 1}");
        _layout.CurrentPageIndex = Math.Clamp(_layout.CurrentPageIndex, 0, _layout.PageNames.Count - 1);
    }

    private void DisposePages()
    {
        _pageIndicator?.Close();
        _pageIndicator = null;
    }

    public void SetPageSwitchEnabled(bool enabled)
    {
        Settings.PageSwitchEnabled = enabled;
        ConfigureMouse();
        RequestSave();
    }

    /// <summary>Yeni bir masaüstü sayfası oluşturur ve dizinini döndürür.</summary>
    public int CreatePage(string? name = null, bool switchTo = false)
    {
        EnsurePagesInitialized();
        string pageName = string.IsNullOrWhiteSpace(name)
            ? $"Sayfa {_layout.PageNames.Count + 1}"
            : name.Trim();
        _layout.PageNames.Add(pageName);
        int index = _layout.PageNames.Count - 1;

        ConfigureMouse();
        UpdateTrayToolTip();
        RequestSave();
        Logger.Info($"Yeni masaüstü sayfası oluşturuldu: {pageName} (dizin {index}).");

        if (switchTo)
            SwitchToPage(index, animate: true);
        else
            ShowPageIndicator();

        return index;
    }

    public void RenamePage(int index, string name)
    {
        name = name.Trim();
        if (name.Length == 0 || index < 0 || index >= _layout.PageNames.Count) return;
        _layout.PageNames[index] = name;
        UpdateTrayToolTip();
        RequestSave();
        if (index == CurrentPageIndex && PageCount > 1)
            ShowPageIndicator();
        Logger.Info($"Sayfa {index + 1} yeniden adlandırıldı: {name}");
    }

    /// <summary>
    /// Bir sayfayı siler; o sayfadaki kutular kaybolmaz, komşu sayfaya taşınır.
    /// Son sayfa silinemez.
    /// </summary>
    public void DeletePage(int index)
    {
        if (PageCount <= 1 || index < 0 || index >= _layout.PageNames.Count) return;

        EndPeek("sayfa silindi");
        int targetAfterRemoval = index > 0 ? index - 1 : 0;

        foreach (FenceConfig f in _layout.Fences)
        {
            if (f.PageIndex == index)
                f.PageIndex = targetAfterRemoval;
            else if (f.PageIndex > index)
                f.PageIndex--;
        }

        string removedName = _layout.PageNames[index];
        _layout.PageNames.RemoveAt(index);

        if (_layout.CurrentPageIndex == index)
            _layout.CurrentPageIndex = targetAfterRemoval;
        else if (_layout.CurrentPageIndex > index)
            _layout.CurrentPageIndex--;

        _layout.CurrentPageIndex = Math.Clamp(_layout.CurrentPageIndex, 0, PageCount - 1);

        // Görünürlükleri yeni sayfa dizinlerine göre eşitle.
        foreach (FenceWindow w in _windows.Values)
            w.SetPageHiddenImmediate(w.Config.PageIndex != CurrentPageIndex);

        ConfigureMouse();
        UpdateTrayToolTip();
        RequestSave();
        if (PageCount > 1)
            ShowPageIndicator();
        Logger.Info($"Sayfa silindi: '{removedName}'. Kutular '{GetPageName(targetAfterRemoval)}' sayfasına taşındı.");
    }

    /// <summary>Önceki (-1) veya sonraki (+1) masaüstü sayfasına döngüsel geçer.</summary>
    public void SwitchPageRelative(int delta)
    {
        if (_shuttingDown || PageCount <= 1 || delta == 0) return;
        int dir = delta > 0 ? 1 : -1;
        int target = (CurrentPageIndex + dir + PageCount) % PageCount;
        SwitchToPage(target, animate: true, slideDirection: dir);
    }

    /// <summary>Verilen masaüstü sayfasına kaydırmalı fade animasyonuyla geçer.</summary>
    public void SwitchToPage(int targetIndex, bool animate = true, int? slideDirection = null)
    {
        if (_shuttingDown) return;
        targetIndex = Math.Clamp(targetIndex, 0, PageCount - 1);
        int oldIndex = CurrentPageIndex;

        if (targetIndex == oldIndex)
        {
            if (PageCount > 1) ShowPageIndicator();
            return;
        }

        EndPeek("sayfa değişti");

        // Gizliyken başka sayfaya geçilirse yeni sayfanın kutuları görünür gelsin.
        if (_quickHidden)
        {
            _quickHidden = false;
            foreach (FenceWindow w in _windows.Values)
                w.ResetQuickHideState();
        }

        int dir = slideDirection ?? (targetIndex > oldIndex ? 1 : -1);
        _layout.CurrentPageIndex = targetIndex;

        foreach (FenceWindow w in _windows.Values)
        {
            if (w.Config.PageIndex == oldIndex)
                w.SlideOutForPageSwitch(dir, animate);
            else if (w.Config.PageIndex == targetIndex)
                w.SlideInForPageSwitch(dir, animate);
            else
                w.SetPageHiddenImmediate(true);
        }

        ShowPageIndicator();
        UpdateTrayToolTip();
        RequestSave();
        Logger.Info($"Masaüstü sayfası değişti: {oldIndex + 1} → {targetIndex + 1} ({GetPageName(targetIndex)}).");
    }

    /// <summary>Bir kutuyu başka bir masaüstü sayfasına taşır.</summary>
    public void MoveFenceToPage(FenceWindow window, int targetPageIndex, bool switchToTarget = false)
    {
        if (targetPageIndex < 0 || targetPageIndex >= PageCount) return;
        int oldPage = window.Config.PageIndex;
        if (oldPage == targetPageIndex) return;

        window.Config.PageIndex = targetPageIndex;

        if (switchToTarget)
        {
            // Kutuyu yeni sayfada açık bırakıp diğerlerini değiştir.
            int dir = targetPageIndex > CurrentPageIndex ? 1 : -1;
            int prevCurrent = CurrentPageIndex;
            _layout.CurrentPageIndex = targetPageIndex;
            foreach (FenceWindow w in _windows.Values)
            {
                if (w == window)
                    w.SetPageHiddenImmediate(false);
                else if (w.Config.PageIndex == prevCurrent)
                    w.SlideOutForPageSwitch(dir, animate: true);
                else if (w.Config.PageIndex == targetPageIndex)
                    w.SlideInForPageSwitch(dir, animate: true);
                else
                    w.SetPageHiddenImmediate(true);
            }
            ShowPageIndicator();
        }
        else if (targetPageIndex != CurrentPageIndex)
        {
            int dir = targetPageIndex > CurrentPageIndex ? 1 : -1;
            window.SlideOutForPageSwitch(dir, animate: true);
            ShowPageIndicator();
        }
        else
        {
            window.SlideInForPageSwitch(1, animate: true);
        }

        UpdateTrayToolTip();
        RequestSave();
        Logger.Info($"'{window.Config.ActiveBucket.Title}' kutusu '{GetPageName(targetPageIndex)}' sayfasına taşındı.");
    }

    /// <summary>Yeni bir sayfa oluşturup kutuyu oraya taşır ve o sayfaya geçer.</summary>
    public void MoveFenceToNewPage(FenceWindow window)
    {
        int newIndex = CreatePage(name: null, switchTo: false);
        MoveFenceToPage(window, newIndex, switchToTarget: true);
    }

    private void ShowPageIndicator()
    {
        if (_shuttingDown) return;
        _pageIndicator ??= new PageIndicatorWindow();
        _pageIndicator.ShowPage(CurrentPageIndex, PageCount, GetPageName(CurrentPageIndex));
    }

    private MenuItem BuildPagesTraySubmenu()
    {
        var pagesMenu = new MenuItem { Header = $"Sayfalar ({GetPageName(CurrentPageIndex)})" };
        for (int i = 0; i < PageCount; i++)
        {
            int idx = i;
            int count = _layout.Fences.Count(f => f.PageIndex == idx);
            string label = $"{idx + 1}. {GetPageName(idx)} ({count} kutu)";
            pagesMenu.Items.Add(TrayItem(label, () => SwitchToPage(idx, animate: true), isChecked: idx == CurrentPageIndex));
        }

        pagesMenu.Items.Add(new Separator());
        pagesMenu.Items.Add(TrayItem("Yeni Sayfa Ekle", () => CreatePage(switchTo: true)));
        pagesMenu.Items.Add(TrayItem("Geçerli Sayfayı Yeniden Adlandır…", () =>
        {
            string? name = DialogHost.PromptText(null, "Sayfayı Yeniden Adlandır", "Yeni sayfa adı:", GetPageName(CurrentPageIndex));
            if (!string.IsNullOrWhiteSpace(name))
                RenamePage(CurrentPageIndex, name);
        }));

        MenuItem deletePageItem = TrayItem("Geçerli Sayfayı Sil", () => DeletePage(CurrentPageIndex));
        deletePageItem.IsEnabled = PageCount > 1;
        pagesMenu.Items.Add(deletePageItem);

        return pagesMenu;
    }

    // ================================================================== Sekmeli Kutular

    /// <summary>Kutuya yeni bir normal sekme ekler, ona geçer ve adını düzenlemeye alır.</summary>
    public void AddNormalTab(FenceWindow window)
    {
        FenceConfig fence = window.Config;
        fence.EnsureTabbed();

        var tab = new FenceTabConfig { Title = "Yeni Sekme" };
        fence.Tabs.Add(tab);
        fence.ActiveTabIndex = fence.Tabs.Count - 1;

        window.RefreshTabsAndContent();
        RequestSave();
        Logger.Info($"Kutuya yeni sekme eklendi: '{tab.Title}'.");
        window.BeginRename();
    }

    /// <summary>Klasör seçtirir ve kutuya yeni bir Klasör Portalı sekmesi ekler.</summary>
    public async void AddPortalTab(FenceWindow window)
    {
        string? folder = DialogHost.PickFolder(window, "Klasör Portalı Sekmesi için klasör seçin", DefaultPortalFolder());
        if (folder is null) return;

        FenceConfig fence = window.Config;
        fence.EnsureTabbed();

        string fallbackTitle = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)) is { Length: > 0 } n ? n : folder;
        var tab = new FenceTabConfig
        {
            Title = fallbackTitle,
            IsFolderPortal = true,
            PortalPath = folder,
        };
        fence.Tabs.Add(tab);
        fence.ActiveTabIndex = fence.Tabs.Count - 1;

        window.RefreshTabsAndContent();
        RequestSave();
        Logger.Info($"Kutuya klasör portalı sekmesi eklendi: {folder}");

        try
        {
            string title = await _portalShell.InvokeAsync(() => DesktopService.GetShellDisplayName(folder));
            if (tab.Title == fallbackTitle && title.Length > 0)
            {
                tab.Title = title;
                window.RefreshTabsUI();
                window.RefreshTitle();
                RequestSave();
            }
        }
        catch (TaskCanceledException)
        {
        }
    }

    public void SwitchTab(FenceWindow window, int tabIndex)
    {
        FenceConfig fence = window.Config;
        if (!fence.IsTabbed) return;
        tabIndex = Math.Clamp(tabIndex, 0, fence.Tabs.Count - 1);
        if (fence.ActiveTabIndex == tabIndex) return;

        fence.ActiveTabIndex = tabIndex;
        window.RefreshTabsAndContent();
        RequestSave();
    }

    public void RenameBucket(FenceWindow window, IFenceBucket bucket, string title)
    {
        title = title.Trim();
        if (title.Length == 0 || title == bucket.Title) return;
        bucket.Title = title;
        window.RefreshTabsUI();
        window.RefreshTitle();
        RequestSave();
    }

    /// <summary>Bu sekme kapatılabilir mi? Portal sekmeleri her zaman, normal sekmeler son normal birim değilse.</summary>
    public bool CanDeleteTab(FenceTabConfig tab) => tab.IsFolderPortal || AllNormalBuckets.Count() > 1;

    /// <summary>
    /// Sekmeyi kapatır; normal sekmenin masaüstü öğeleri kaybolmaz, varsayılan kutuya/sekmeye taşınır.
    /// Portal sekmesinde diskteki klasöre asla dokunulmaz.
    /// </summary>
    public void DeleteTab(FenceWindow window, FenceTabConfig tab)
    {
        FenceConfig fence = window.Config;
        if (!fence.IsTabbed || !fence.Tabs.Contains(tab) || !CanDeleteTab(tab)) return;

        if (!tab.IsFolderPortal)
        {
            if (IsDefault(tab))
                _layout.DefaultFenceId = AllNormalBuckets.First(b => b != tab).Id;

            IFenceBucket target = DefaultBucket!;
            foreach (string path in tab.ItemPaths)
            {
                if (!ContainsPath(target.ItemPaths, path))
                    target.ItemPaths.Add(path);
            }
        }

        int idx = fence.Tabs.IndexOf(tab);
        fence.Tabs.RemoveAt(idx);
        CollapseSingleTabPreservingDefault(fence);
        if (fence.IsTabbed)
            fence.ActiveTabIndex = Math.Clamp(fence.ActiveTabIndex, 0, fence.Tabs.Count - 1);

        window.RefreshTabsAndContent();
        DistributeItems();
        RequestSave();
        Logger.Info($"Sekme kapatıldı: '{tab.Title}'.");
    }

    /// <summary>Sekmelerin sırasını değiştirir.</summary>
    public void ReorderTab(FenceWindow window, int fromIndex, int toIndex)
    {
        FenceConfig fence = window.Config;
        if (!fence.IsTabbed) return;
        if (fromIndex < 0 || fromIndex >= fence.Tabs.Count || toIndex < 0 || toIndex >= fence.Tabs.Count || fromIndex == toIndex)
            return;

        FenceTabConfig active = fence.Tabs[Math.Clamp(fence.ActiveTabIndex, 0, fence.Tabs.Count - 1)];
        FenceTabConfig moving = fence.Tabs[fromIndex];
        fence.Tabs.RemoveAt(fromIndex);
        fence.Tabs.Insert(toIndex, moving);
        fence.ActiveTabIndex = fence.Tabs.IndexOf(active);

        window.RefreshTabsUI();
        RequestSave();
    }

    /// <summary>
    /// Bir sekmeyi mevcut kutudan ayırıp verilen ekrandaki (DIP) konumda bağımsız yeni bir kutu olarak açar.
    /// </summary>
    public void DetachTab(FenceWindow sourceWindow, FenceTabConfig tab, double screenLeftDip, double screenTopDip)
    {
        FenceConfig src = sourceWindow.Config;
        if (!src.IsTabbed || !src.Tabs.Contains(tab)) return;

        bool wasDefault = _layout.DefaultFenceId == tab.Id;
        src.Tabs.Remove(tab);
        CollapseSingleTabPreservingDefault(src);
        if (src.IsTabbed)
            src.ActiveTabIndex = Math.Clamp(src.ActiveTabIndex, 0, src.Tabs.Count - 1);

        // Tek sekmeliden yükseltilirken Tabs[0].Id == src.Id olabilir; yeni kutunun Id'si çakışmasın.
        Guid newId = tab.Id == src.Id || _windows.ContainsKey(tab.Id) ? Guid.NewGuid() : tab.Id;
        if (wasDefault)
            _layout.DefaultFenceId = newId;

        var detached = new FenceConfig
        {
            Id = newId,
            Title = tab.Title,
            Left = screenLeftDip,
            Top = screenTopDip,
            Width = src.Width,
            Height = src.Height,
            BackgroundColor = src.BackgroundColor,
            Opacity = src.Opacity,
            FontSize = src.FontSize,
            VisibilityMode = src.VisibilityMode,
            ExcludeFromQuickHide = src.ExcludeFromQuickHide,
            PageIndex = src.PageIndex,
            IsFolderPortal = tab.IsFolderPortal,
            PortalPath = tab.PortalPath,
            PortalSort = tab.PortalSort,
            Rules = tab.Rules,
            ItemPaths = tab.ItemPaths,
        };
        EnsureOnScreen(detached);

        _layout.Fences.Add(detached);
        sourceWindow.RefreshTabsAndContent();
        Open(detached);
        DistributeItems();
        RequestSave();
        Logger.Info($"Sekme ayrı kutu olarak çıkarıldı: '{detached.Title}'.");
    }

    /// <summary>Tek bir kutunun etkin sekmesinin masaüstü öğelerini yeniler.</summary>
    internal void RefreshWindowItems(FenceWindow window)
    {
        if (!_hasSnapshot || window.ActiveBucket.IsFolderPortal) return;

        var list = new List<DesktopItemViewModel>(window.ActiveBucket.ItemPaths.Count);
        foreach (string path in window.ActiveBucket.ItemPaths)
        {
            if (_items.TryGetValue(path, out DesktopItemViewModel? vm))
                list.Add(vm);
        }
        window.SetItems(list);
    }

    private void CollapseSingleTabPreservingDefault(FenceConfig fence)
    {
        if (fence.Tabs.Count != 1) return;
        Guid remainingId = fence.Tabs[0].Id;
        bool remainingWasDefault = _layout.DefaultFenceId == remainingId;
        fence.CollapseIfSingleTab();
        if (remainingWasDefault)
            _layout.DefaultFenceId = fence.Id;
    }

    // ================================================================== Kutuyu Kutuya Sürükleyip Sekme Yapma

    private FenceWindow? _mergeTarget;

    /// <summary>Bir kutu taşınırken imleç başka bir kutunun başlığındaysa o kutuyu sekme birleştirme hedefi olarak vurgular.</summary>
    internal void UpdateMergeTarget(FenceWindow dragged)
    {
        FenceWindow? next = null;
        if (Native.NativeMethods.GetCursorPos(out Native.NativeMethods.POINT pt))
        {
            foreach (FenceWindow w in _windows.Values)
            {
                if (w == dragged || w.Config.PageIndex != dragged.Config.PageIndex) continue;
                if (w.IsPointInTitleBar(pt.X, pt.Y))
                {
                    next = w;
                    break;
                }
            }
        }

        if (ReferenceEquals(_mergeTarget, next)) return;
        _mergeTarget?.SetMergeHighlight(false);
        _mergeTarget = next;
        _mergeTarget?.SetMergeHighlight(true);
    }

    /// <summary>Taşıma bittiğinde etkin bir birleştirme hedefi varsa kaynak kutuyu hedefe sekme olarak ekler.</summary>
    internal bool TryCompleteMerge(FenceWindow source)
    {
        FenceWindow? target = _mergeTarget;
        _mergeTarget?.SetMergeHighlight(false);
        _mergeTarget = null;

        if (target is null || target == source || !_windows.ContainsKey(target.Config.Id))
            return false;

        MergeFenceInto(source, target);
        return true;
    }

    /// <summary>Kaynak kutunun tüm sekmelerini/içeriğini hedef kutuya yeni sekmeler olarak taşır; diskteki dosyalara dokunmaz.</summary>
    public void MergeFenceInto(FenceWindow source, FenceWindow target)
    {
        FenceConfig src = source.Config;
        FenceConfig dst = target.Config;
        if (src == dst) return;

        dst.EnsureTabbed();
        int firstAddedIndex = dst.Tabs.Count;

        foreach (IFenceBucket b in src.AllBuckets.ToList())
        {
            Guid newTabId = b.Id == dst.Id ? Guid.NewGuid() : b.Id;
            if (_layout.DefaultFenceId == b.Id)
                _layout.DefaultFenceId = newTabId;

            dst.Tabs.Add(new FenceTabConfig
            {
                Id = newTabId,
                Title = b.Title,
                IsFolderPortal = b.IsFolderPortal,
                PortalPath = b.PortalPath,
                PortalSort = b.PortalSort,
                Rules = b.Rules,
                ItemPaths = b.ItemPaths,
            });
        }

        dst.ActiveTabIndex = Math.Clamp(firstAddedIndex, 0, dst.Tabs.Count - 1);
        _layout.Fences.Remove(src);
        source.CloseIntentionally();

        target.RefreshTabsAndContent();
        DistributeItems();
        RequestSave();
        target.ShowToast("Sekme olarak birleştirildi");
        Logger.Info($"'{src.Title}' kutusu '{dst.Title}' kutusuna sekme olarak birleştirildi.");
    }

    // ================================================================== Gizlilik, Kenar Katlama, Görünüm, Yedek & Sıfırlama

    public void SetPrivacyMode(bool enabled)
    {
        Settings.PrivacyMode = enabled;
        foreach (FenceWindow w in _windows.Values)
            w.ApplyPrivacyMode();
        UpdateTrayToolTip();
        RequestSave();
        Logger.Info(enabled ? "Gizlilik Modu açıldı." : "Gizlilik Modu kapatıldı.");
    }

    public void SetAutoRollUpAtEdge(bool enabled)
    {
        Settings.AutoRollUpAtEdge = enabled;
        RequestSave();
    }

    public void SetCornerStyle(CornerStyle style)
    {
        Settings.CornerStyle = style;
        foreach (FenceWindow w in _windows.Values)
            w.ApplyCornerStyle();
        RequestSave();
    }

    public void SetDefaultTitleVisibility(TitleVisibilityMode mode)
    {
        Settings.DefaultTitleVisibility = mode;
        foreach (FenceWindow w in _windows.Values)
            w.ApplyTitleStyle();
        RequestSave();
    }

    /// <summary>Tüm yerleşim ve ayarları seçilen JSON dosyasına dışa aktarır.</summary>
    public void ExportBackup(string destinationPath)
    {
        SyncAllFromWindows();
        _persistence.ExportTo(destinationPath, _layout);
        Logger.Info($"Ayarlar dışa aktarıldı: {destinationPath}");
    }

    /// <summary>Dışa aktarılmış bir JSON yedeğini doğrular ve tüm kutuları yeniden yükler (diskteki dosyalara dokunmaz).</summary>
    public void ImportBackup(string sourcePath)
    {
        LayoutData imported = _persistence.ImportFrom(sourcePath);
        ReloadFromLayout(imported);
        Logger.Info($"Ayarlar içe aktarıldı: {sourcePath}");
    }

    /// <summary>Kutuları ve yerleşimi varsayılan tek "Masaüstü" kutusuna sıfırlar (gerçek masaüstü dosyalarına asla dokunmaz).</summary>
    public void ResetToDefaults()
    {
        var fresh = new LayoutData();
        ReloadFromLayout(fresh);
        Logger.Info("DeskFence varsayılan yerleşime sıfırlandı.");
    }

    private void ReloadFromLayout(LayoutData next)
    {
        EndPeek("yeniden yükleme");
        _quickHidden = false;

        foreach (FenceWindow w in _windows.Values.ToList())
            w.CloseIntentionally();
        _windows.Clear();

        _layout.Settings = next.Settings;
        _layout.DefaultFenceId = next.DefaultFenceId;
        _layout.PageNames = next.PageNames;
        _layout.CurrentPageIndex = next.CurrentPageIndex;
        _layout.Fences = next.Fences;
        EnsurePagesInitialized();

        if (!AllNormalBuckets.Any())
        {
            Rect work = SystemParameters.WorkArea;
            var first = new FenceConfig
            {
                Title = "Masaüstü",
                Left = work.Left + 40,
                Top = work.Top + 40,
                Width = 420,
                Height = 300,
                PageIndex = 0,
            };
            _layout.Fences.Add(first);
            _layout.DefaultFenceId = first.Id;
        }

        foreach (FenceConfig fence in _layout.Fences)
        {
            EnsureOnScreen(fence);
            Open(fence);
        }

        ConfigureMouse();
        RegisterPeekHotKey();
        _ = ApplyDesktopIconsAsync();
        if (_hasSnapshot)
            ApplySnapshot(_snapshot);
        SaveNow();
        UpdateTrayToolTip();
    }
}

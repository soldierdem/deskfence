using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DeskFence.Models;
using DeskFence.Native;
using DeskFence.Services;

namespace DeskFence.Views;

/// <summary>
/// Tüm ayarlar tek pencerede. Değişiklikler anında uygulanır ve kaydedilir (Kapat yalnızca pencereyi kapatır).
/// Pencere her etkinleştiğinde değerleri yeniden okur; tepsi veya kutu menüsünden yapılan değişiklikler de görünür.
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly FenceManager _manager;
    private bool _loading;

    public SettingsWindow(FenceManager manager)
    {
        InitializeComponent();
        _manager = manager;

        Version? v = Assembly.GetExecutingAssembly().GetName().Version;
        VersionText.Text = v is null ? "DeskFence" : $"DeskFence {v.Major}.{v.Minor}.{v.Build}";

        Activated += (_, _) => LoadValues();
        LoadValues();
    }

    private AppSettings Settings => _manager.Settings;

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (PageGeneral is null || sender is not RadioButton { Tag: string tag }) return;
        PageGeneral.Visibility = tag == "0" ? Visibility.Visible : Visibility.Collapsed;
        PageAppearance.Visibility = tag == "1" ? Visibility.Visible : Visibility.Collapsed;
        PageInteraction.Visibility = tag == "2" ? Visibility.Visible : Visibility.Collapsed;
        PageLayout.Visibility = tag == "3" ? Visibility.Visible : Visibility.Collapsed;
        PageBackup.Visibility = tag == "4" ? Visibility.Visible : Visibility.Collapsed;
        ContentScroll?.ScrollToTop();
    }

    private void LoadValues()
    {
        _loading = true;
        try
        {
            SidebarSummary.Text = $"{_manager.FenceCount} kutu · {_manager.PageCount} sayfa";
            StartWithWindowsBox.IsChecked = StartupRegistration.IsEnabled();
            StartupNote.Text = StartupRegistration.PointsElsewhere()
                ? "Başlangıç kaydı başka bir DeskFence.exe konumunu gösteriyor. İşaretlerseniz bu konumla güncellenir."
                : $"Konum: {Environment.ProcessPath}";

            QuickHideBox.IsChecked = Settings.QuickHideEnabled;
            HideIconsBox.IsChecked = Settings.HideDesktopIcons;
            RestoreIconsBox.IsChecked = Settings.RestoreDesktopIconsOnExit;

            LockBox.IsChecked = Settings.LockFences;
            PrivacyModeBox.IsChecked = Settings.PrivacyMode;
            AutoRollUpEdgeBox.IsChecked = Settings.AutoRollUpAtEdge;
            SnapBox.IsChecked = Settings.SnapEnabled;
            SnapSlider.Value = Settings.SnapDistance;
            SnapSlider.IsEnabled = Settings.SnapEnabled;
            SnapValueText.Text = $"{Settings.SnapDistance} px";

            foreach (ComboBoxItem item in BackdropBox.Items)
            {
                if (item.Tag is string tag && tag == Settings.Backdrop.ToString())
                    BackdropBox.SelectedItem = item;
            }
            TransparencyNote.Visibility = WindowEffects.IsSystemTransparencyEnabled() ? Visibility.Collapsed : Visibility.Visible;
            SelectByTag(VisibilityBox, Settings.DefaultVisibilityMode.ToString());
            ChameleonSlider.Value = Math.Round(Settings.ChameleonOpacity * 100);
            ChameleonValueText.Text = $"%{(int)Math.Round(Settings.ChameleonOpacity * 100)}";
            SelectByTag(CornerStyleBox, Settings.CornerStyle.ToString());
            SelectByTag(TitleVisibilityBox, Settings.DefaultTitleVisibility.ToString());

            if (!_capturingHotKey)
            {
                PeekHotKeyBox.Text = HotKeyText(Settings.PeekHotKey);
                UpdatePeekStatus();
            }
            SelectByTag(DragCreateBox, Settings.DragCreateTrigger.ToString());
            PageSwitchBox.IsChecked = Settings.PageSwitchEnabled;
            LoadPages();

            ReduceBlurBox.IsChecked = Settings.ReduceBlurWhileDragging;
            HardwareBox.IsChecked = Settings.HardwareAcceleration;
            UpdateHardwareNote();

            DisplayRun.Text = _manager.CurrentDisplayDescription;
            AutoRestoreBox.IsChecked = Settings.AutoRestoreLayoutPerDisplay;
            LoadSnapshots();
        }
        finally
        {
            _loading = false;
        }
    }

    // ------------------------------------------------------------------ Genel

    private void StartWithWindows_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _manager.SetStartWithWindows(StartWithWindowsBox.IsChecked == true);
        LoadValues(); // Kayıt defterindeki gerçek durumu göster.
    }

    private void QuickHide_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _manager.SetQuickHideEnabled(QuickHideBox.IsChecked == true);
    }

    private void HideIcons_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _manager.SetHideDesktopIcons(HideIconsBox.IsChecked == true);
    }

    private void RestoreIcons_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _manager.SetRestoreDesktopIconsOnExit(RestoreIconsBox.IsChecked == true);
    }

    // ------------------------------------------------------------------ Peek ve kutu çizme

    private bool _capturingHotKey;

    private static string HotKeyText(string? gesture) =>
        string.IsNullOrWhiteSpace(gesture) ? "(yok)"
        : HotKeyGesture.TryParse(gesture, out HotKeyGesture g) ? g.ToDisplayString()
        : gesture;

    private void UpdatePeekStatus(string? error = null)
    {
        if (error is not null)
            PeekStatus.Text = error;
        else if (string.IsNullOrWhiteSpace(Settings.PeekHotKey))
            PeekStatus.Text = "Kısayol yok; Peek tepsi simgesine tek tıklayarak açılabilir.";
        else if (_manager.IsPeekHotKeyRegistered)
            PeekStatus.Text = "Kısayol etkin.";
        else
            PeekStatus.Text = "Bu kısayol kaydedilemedi: başka bir uygulama kullanıyor olabilir. Başka bir birleşim deneyin.";
    }

    private void PeekHotKeyBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        _capturingHotKey = true;
        _manager.SuspendPeekHotKey(true);
        PeekHotKeyBox.Text = "Tuşlara basın…";
        PeekStatus.Text = "Yeni birleşime basın (ör. Win+Shift+Boşluk). Esc: vazgeç.";
    }

    private void PeekHotKeyBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (!_capturingHotKey) return;
        _capturingHotKey = false;
        _manager.SuspendPeekHotKey(false);
        PeekHotKeyBox.Text = HotKeyText(Settings.PeekHotKey);
        UpdatePeekStatus();
    }

    private void PeekHotKeyBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        e.Handled = true;
        Key key = e.Key switch
        {
            Key.System => e.SystemKey,
            Key.ImeProcessed => e.ImeProcessedKey,
            _ => e.Key,
        };
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift
            or Key.LWin or Key.RWin or Key.None or Key.DeadCharProcessed)
            return; // Yalnız değiştirici tuş: asıl tuşu bekle.

        bool ctrl = Keyboard.IsKeyDown(Key.LeftCtrl) || Keyboard.IsKeyDown(Key.RightCtrl);
        bool alt = Keyboard.IsKeyDown(Key.LeftAlt) || Keyboard.IsKeyDown(Key.RightAlt);
        bool shift = Keyboard.IsKeyDown(Key.LeftShift) || Keyboard.IsKeyDown(Key.RightShift);
        bool win = Keyboard.IsKeyDown(Key.LWin) || Keyboard.IsKeyDown(Key.RWin);

        if (key == Key.Escape && !ctrl && !alt && !shift && !win)
        {
            Keyboard.ClearFocus();
            CloseButtonFocus();
            return;
        }
        if (!ctrl && !alt && !shift && !win)
        {
            PeekStatus.Text = "En az bir değiştirici tuş gerekli (Ctrl, Alt, Shift veya Win).";
            return;
        }
        if (shift && !ctrl && !alt && !win)
        {
            PeekStatus.Text = "Yalnız Shift ile birleşim yazı yazarken çakışır; Ctrl, Alt veya Win ekleyin.";
            return;
        }
        if (win && !ctrl && !alt && !shift && key == Key.Space)
        {
            PeekStatus.Text = "Win+Boşluk Windows'un klavye dili kısayolu; örneğin Win+Shift+Boşluk deneyin.";
            return;
        }

        var gesture = new HotKeyGesture(ctrl, alt, shift, win, key);
        ApplyHotKey(gesture.ToString());
    }

    /// <summary>Odağı kutudan çeker (yakalama biter, kısayol yeniden kaydedilir).</summary>
    private void CloseButtonFocus() => FocusManager.SetFocusedElement(this, this);

    private void ApplyHotKey(string gesture)
    {
        _capturingHotKey = false;
        bool ok = _manager.SetPeekHotKey(gesture);
        PeekHotKeyBox.Text = HotKeyText(gesture);
        UpdatePeekStatus(ok ? null : "Bu kısayol kaydedilemedi: başka bir uygulama kullanıyor olabilir. Başka bir birleşim deneyin.");
        Keyboard.ClearFocus();
        CloseButtonFocus();
    }

    private void PeekHotKeyDefault_Click(object sender, RoutedEventArgs e) => ApplyHotKey(new AppSettings().PeekHotKey);

    private void PeekHotKeyClear_Click(object sender, RoutedEventArgs e) => ApplyHotKey("");

    private void DragCreate_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || DragCreateBox.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        if (Enum.TryParse(tag, out DragCreateTrigger trigger))
            _manager.SetDragCreateTrigger(trigger);
    }

    private void PageSwitch_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _manager.SetPageSwitchEnabled(PageSwitchBox.IsChecked == true);
    }

    private sealed record PageRow(int Index, string Label, string Badge);

    private void LoadPages(int? selectIndex = null)
    {
        int keep = selectIndex ?? (PagesList.SelectedItem as PageRow)?.Index ?? _manager.CurrentPageIndex;
        int current = _manager.CurrentPageIndex;
        var rows = Enumerable.Range(0, _manager.PageCount)
            .Select(i => new PageRow(i, $"{i + 1}. {_manager.GetPageName(i)}", i == current ? "Etkin" : string.Empty))
            .ToList();
        PagesList.ItemsSource = rows;
        PagesList.SelectedItem = rows.FirstOrDefault(r => r.Index == keep) ?? rows.FirstOrDefault();
        UpdatePageButtons();
    }

    private void UpdatePageButtons()
    {
        bool hasSelection = PagesList.SelectedItem is PageRow;
        SwitchPageButton.IsEnabled = hasSelection && ((PageRow)PagesList.SelectedItem!).Index != _manager.CurrentPageIndex;
        RenamePageButton.IsEnabled = hasSelection;
        DeletePageButton.IsEnabled = hasSelection && _manager.PageCount > 1;
    }

    private void PagesList_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdatePageButtons();

    private void PagesList_MouseDoubleClick(object sender, MouseButtonEventArgs e) => SwitchSelectedPage();

    private void SwitchPage_Click(object sender, RoutedEventArgs e) => SwitchSelectedPage();

    private void SwitchSelectedPage()
    {
        if (PagesList.SelectedItem is not PageRow row) return;
        _manager.SwitchToPage(row.Index, animate: true);
        LoadValues();
    }

    private void AddPage_Click(object sender, RoutedEventArgs e)
    {
        int idx = _manager.CreatePage(switchTo: true);
        LoadValues();
        LoadPages(idx);
    }

    private void RenamePage_Click(object sender, RoutedEventArgs e)
    {
        if (PagesList.SelectedItem is not PageRow row) return;
        string? name = DialogHost.PromptText(this, "Sayfayı Yeniden Adlandır", "Yeni sayfa adı:", _manager.GetPageName(row.Index));
        if (string.IsNullOrWhiteSpace(name)) return;
        _manager.RenamePage(row.Index, name);
        LoadValues();
        LoadPages(row.Index);
    }

    private void DeletePage_Click(object sender, RoutedEventArgs e)
    {
        if (PagesList.SelectedItem is not PageRow row || _manager.PageCount <= 1) return;
        if (MessageBox.Show(this,
                $"\"{_manager.GetPageName(row.Index)}\" sayfası silinsin mi? Bu sayfadaki kutular komşu sayfaya taşınır.",
                "DeskFence", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        _manager.DeletePage(row.Index);
        LoadValues();
    }

    private static void SelectByTag(ComboBox box, string tag)
    {
        foreach (ComboBoxItem item in box.Items)
        {
            if (item.Tag is string t && t == tag)
                box.SelectedItem = item;
        }
    }

    // ------------------------------------------------------------------ Kutular

    private void Lock_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _manager.SetLockFences(LockBox.IsChecked == true);
    }

    private void PrivacyMode_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _manager.SetPrivacyMode(PrivacyModeBox.IsChecked == true);
    }

    private void AutoRollUpEdge_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _manager.SetAutoRollUpAtEdge(AutoRollUpEdgeBox.IsChecked == true);
    }

    private void Snap_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _manager.SetSnap(SnapBox.IsChecked == true);
        SnapSlider.IsEnabled = SnapBox.IsChecked == true;
    }

    private void SnapSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (SnapValueText is null) return; // InitializeComponent sırasında.
        int value = (int)Math.Round(e.NewValue);
        SnapValueText.Text = $"{value} px";
        if (!_loading)
            _manager.SetSnap(Settings.SnapEnabled, value);
    }

    // ------------------------------------------------------------------ Görünüm

    private void Backdrop_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || BackdropBox.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        if (Enum.TryParse(tag, out BackdropMode mode))
            _manager.SetBackdrop(mode);
    }

    private void Visibility_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || VisibilityBox.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        if (Enum.TryParse(tag, out FenceVisibilityMode mode))
        {
            _manager.SetDefaultVisibilityMode(mode);
        }
    }

    private void ChameleonSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (ChameleonValueText is null) return; // InitializeComponent sırasında.
        int value = (int)Math.Round(e.NewValue);
        ChameleonValueText.Text = $"%{value}";
        if (!_loading)
            _manager.SetChameleonOpacity(value / 100.0);
    }

    private void CornerStyle_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || CornerStyleBox.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        if (Enum.TryParse(tag, out CornerStyle style))
            _manager.SetCornerStyle(style);
    }

    private void TitleVisibility_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || TitleVisibilityBox.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        if (Enum.TryParse(tag, out TitleVisibilityMode mode))
            _manager.SetDefaultTitleVisibility(mode);
    }

    private void ReduceBlur_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _manager.SetReduceBlurWhileDragging(ReduceBlurBox.IsChecked == true);
    }

    private void Hardware_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _manager.SetHardwareAcceleration(HardwareBox.IsChecked == true);
        UpdateHardwareNote();
    }

    private void UpdateHardwareNote()
    {
        HardwareNote.Text = Settings.HardwareAcceleration != _manager.IsHardwareRendering
            ? "DeskFence'i yeniden başlatınca uygulanır (tepsi simgesi → Çıkış, sonra yeniden açın)."
            : "Kapalıyken GPU sürücüsü yüklenmez: yaklaşık 80 MB daha az bellek. Akrilik ve bulanıklık bundan etkilenmez.";
    }

    // ------------------------------------------------------------------ Ekran düzeni / yedekler

    private void AutoRestore_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _manager.SetAutoRestoreLayout(AutoRestoreBox.IsChecked == true);
    }

    private sealed record SnapshotRow(Guid Id, string Title, string Detail, bool MatchesCurrentDisplay);

    private void LoadSnapshots(Guid? select = null)
    {
        Guid? keep = select ?? (SnapshotList.SelectedItem as SnapshotRow)?.Id;
        string current = _manager.CurrentDisplaySignature;
        var rows = _manager.Snapshots.Select(s => new SnapshotRow(
            s.Id,
            s.IsAutomatic ? $"Otomatik — {DisplayLayout.DescribeSignature(s.DisplaySignature)}" : s.Name,
            $"{s.CreatedUtc.ToLocalTime():d MMM yyyy HH:mm} · {s.Fences.Count} kutu"
                + (s.DisplaySignature == current ? " · bu ekran düzeni" : " · farklı ekran düzeni"),
            s.DisplaySignature == current)).ToList();

        SnapshotList.ItemsSource = rows;
        SnapshotList.SelectedItem = rows.FirstOrDefault(r => r.Id == keep);
        UpdateSnapshotButtons();
    }

    private void UpdateSnapshotButtons()
    {
        bool selected = SnapshotList.SelectedItem is SnapshotRow;
        RestoreButton.IsEnabled = selected;
        DeleteButton.IsEnabled = selected;
    }

    private void SnapshotList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateSnapshotButtons();
        SnapshotStatus.Text = SnapshotList.SelectedItem is SnapshotRow { MatchesCurrentDisplay: false }
            ? "Bu yedek farklı bir ekran düzeninde alındı. Geri yüklenirse ekran dışına düşen kutular görünür alana çekilir."
            : string.Empty;
    }

    private void TakeSnapshot_Click(object sender, RoutedEventArgs e)
    {
        LayoutSnapshot snapshot = _manager.TakeSnapshot();
        LoadSnapshots(snapshot.Id);
        SnapshotStatus.Text = $"Yedek alındı: {snapshot.Name}";
    }

    private void RestoreSnapshot_Click(object sender, RoutedEventArgs e) => RestoreSelected();

    private void SnapshotList_MouseDoubleClick(object sender, MouseButtonEventArgs e) => RestoreSelected();

    private void RestoreSelected()
    {
        if (SnapshotList.SelectedItem is not SnapshotRow row) return;
        int applied = _manager.RestoreSnapshot(row.Id);
        SnapshotStatus.Text = applied == 0
            ? "Bu yedekteki kutuların hiçbiri artık yok."
            : $"{applied} kutunun konumu geri yüklendi.";
    }

    private void DeleteSnapshot_Click(object sender, RoutedEventArgs e)
    {
        if (SnapshotList.SelectedItem is not SnapshotRow row) return;
        if (MessageBox.Show(this, $"\"{row.Title}\" yedeği silinsin mi?", "DeskFence",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        _manager.DeleteSnapshot(row.Id);
        LoadSnapshots();
        SnapshotStatus.Text = "Yedek silindi.";
    }

    // ------------------------------------------------------------------ Taşıma ve sıfırlama

    private void ExportBackup_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "DeskFence Ayarlarını Dışa Aktar",
            Filter = "JSON yedek dosyası (*.json)|*.json",
            FileName = $"DeskFence-yedek-{DateTime.Now:yyyyMMdd}.json",
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            _manager.ExportBackup(dialog.FileName);
            BackupStatus.Text = $"Dışa aktarıldı: {dialog.FileName}";
        }
        catch (Exception ex)
        {
            Logger.Error("Ayarlar dışa aktarılamadı.", ex);
            MessageBox.Show(this, $"Dışa aktarma başarısız:\n\n{ex.Message}", "DeskFence",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ImportBackup_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "DeskFence Yedeğini İçe Aktar",
            Filter = "JSON yedek dosyası (*.json)|*.json",
        };
        if (dialog.ShowDialog(this) != true) return;

        if (MessageBox.Show(this,
                "Mevcut kutu düzeniniz ve ayarlarınız seçilen yedekle değiştirilecek (masaüstü dosyalarınıza dokunulmaz). Devam edilsin mi?",
                "DeskFence", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        try
        {
            _manager.ImportBackup(dialog.FileName);
            LoadValues();
            BackupStatus.Text = "Yedek başarıyla içe aktarıldı.";
        }
        catch (Exception ex)
        {
            Logger.Error("Yedek içe aktarılamadı.", ex);
            MessageBox.Show(this, $"Yedek dosyası okunamadı:\n\n{ex.Message}", "DeskFence",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ResetDefaults_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this,
                "Tüm kutu yerleşimi ve ayarlar varsayılana sıfırlanacak.\nGerçek masaüstü dosyalarınıza dokunulmaz; tüm öğeler tek bir 'Masaüstü' kutusunda toplanır.\n\nDevam edilsin mi?",
                "DeskFence", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;

        _manager.ResetToDefaults();
        LoadValues();
        BackupStatus.Text = "Varsayılan yerleşime sıfırlandı.";
    }

    // ------------------------------------------------------------------ Alt çubuk

    private void OpenDataFolder_Click(object sender, RoutedEventArgs e) =>
        ShellLauncher.Open(new[] { LayoutPersistence.AppDataFolder });

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}

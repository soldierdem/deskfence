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

    private void LoadValues()
    {
        _loading = true;
        try
        {
            StartWithWindowsBox.IsChecked = StartupRegistration.IsEnabled();
            StartupNote.Text = StartupRegistration.PointsElsewhere()
                ? "Başlangıç kaydı başka bir DeskFence.exe konumunu gösteriyor. İşaretlerseniz bu konumla güncellenir."
                : $"Konum: {Environment.ProcessPath}";

            QuickHideBox.IsChecked = Settings.QuickHideEnabled;
            HideIconsBox.IsChecked = Settings.HideDesktopIcons;
            RestoreIconsBox.IsChecked = Settings.RestoreDesktopIconsOnExit;

            LockBox.IsChecked = Settings.LockFences;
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

    // ------------------------------------------------------------------ Kutular

    private void Lock_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _manager.SetLockFences(LockBox.IsChecked == true);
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

    // ------------------------------------------------------------------ Alt çubuk

    private void OpenDataFolder_Click(object sender, RoutedEventArgs e) =>
        ShellLauncher.Open(new[] { LayoutPersistence.AppDataFolder });

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}

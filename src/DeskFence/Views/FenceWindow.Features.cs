using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using DeskFence.Models;
using DeskFence.Native;
using DeskFence.ViewModels;

namespace DeskFence.Views;

/// <summary>
/// Gelişmiş kutu özellikleri: Liste Görünümü, Simge Boyutu, Anlık Arama/Filtreleme,
/// Gizlilik Modu, Başlık Görünürlüğü/Hizalaması, Köşe Stili, Duvar Kağıdı Renk Örnekleme,
/// Sekme Birleştirme Vurgusu ve Ekran Kenarında Otomatik Katlama.
/// </summary>
public partial class FenceWindow
{
    private static readonly Brush TitleBarDefaultBrush = FreezeBrush(new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF)));

    private string _searchQuery = string.Empty;
    private bool _privacyTempPeek;
    private bool _autoRolledAtEdge;

    // ================================================================ Görünüm Modu (Izgara / Liste) & Simge Boyutu

    public void ApplyViewMode()
    {
        bool list = Config.ViewMode == FenceViewMode.List;
        ItemsList.ItemsPanel = (ItemsPanelTemplate)Resources[list ? "FenceListPanel" : "FenceGridPanel"];
        ItemsList.ItemTemplate = (DataTemplate)Resources[list ? "FenceListItemTemplate" : "FenceItemTemplate"];
        ItemsList.ItemContainerStyle = (Style)Resources[list ? "FenceListItemStyle" : "FenceItemStyle"];
        ApplyFontSize();
    }

    private void ApplyIconSizeResources()
    {
        int iconSize = Math.Clamp(Config.IconSize, 24, 72);
        double fs = Math.Clamp(Config.FontSize, 8, 24);
        Resources["ItemIconSize"] = (double)iconSize;
        Resources["ItemWidth"] = Math.Round(Math.Max(iconSize + 28, 76 + (fs - 12) * 5));
    }

    private void ViewMode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag } || !Enum.TryParse(tag, out FenceViewMode mode)) return;
        Config.ViewMode = mode;
        ApplyViewMode();
        _manager.RequestSave();
    }

    private void IconSize_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag } || !int.TryParse(tag, out int size)) return;
        Config.IconSize = Math.Clamp(size, 24, 72);
        ApplyFontSize();
        _manager.RequestSave();
    }

    // ================================================================ Anlık Arama / Filtreleme (Ctrl+F)

    public bool IsSearchOpen => SearchBar.Visibility == Visibility.Visible;

    public void OpenSearch()
    {
        if (Config.IsRolledUp)
            ToggleRollUp();

        SearchBar.Visibility = Visibility.Visible;
        Activate();
        SearchBox.Focus();
        Keyboard.Focus(SearchBox);
        SearchBox.SelectAll();
    }

    public void CloseSearch()
    {
        if (SearchBar.Visibility != Visibility.Visible && _searchQuery.Length == 0) return;
        _searchQuery = string.Empty;
        SearchBox.Text = string.Empty;
        SearchPlaceholder.Visibility = Visibility.Visible;
        SearchBar.Visibility = Visibility.Collapsed;
        ApplySearchFilter();
    }

    private void ApplySearchFilter()
    {
        ICollectionView view = CollectionViewSource.GetDefaultView(Items);
        if (string.IsNullOrWhiteSpace(_searchQuery))
        {
            view.Filter = null;
        }
        else
        {
            string q = _searchQuery.Trim();
            view.Filter = obj => obj is DesktopItemViewModel vm && MatchesSearch(vm.DisplayName, q);
        }
        UpdateEmptyHint();
    }

    private static bool MatchesSearch(string text, string query) =>
        text.Contains(query, StringComparison.InvariantCultureIgnoreCase)
        || CultureInfo.CurrentCulture.CompareInfo.IndexOf(text, query, CompareOptions.IgnoreCase) >= 0;

    private void SearchButton_Click(object sender, RoutedEventArgs e)
    {
        if (IsSearchOpen) CloseSearch();
        else OpenSearch();
    }

    private void SearchMenu_Click(object sender, RoutedEventArgs e) =>
        Dispatcher.InvokeAsync(OpenSearch, DispatcherPriority.Input);

    private void SearchClose_Click(object sender, RoutedEventArgs e) => CloseSearch();

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _searchQuery = SearchBox.Text;
        SearchPlaceholder.Visibility = string.IsNullOrEmpty(_searchQuery) ? Visibility.Visible : Visibility.Collapsed;
        ApplySearchFilter();
    }

    private void SearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            CloseSearch();
            e.Handled = true;
        }
        else if (e.Key == Key.Down && ItemsList.Items.Count > 0)
        {
            ItemsList.SelectedIndex = 0;
            ItemsList.Focus();
            e.Handled = true;
        }
    }

    // ================================================================ Gizlilik Modu (Privacy Mode)

    public bool IsEffectivelyPrivate => (_manager.Settings.PrivacyMode || Config.IsPrivate) && !_privacyTempPeek;

    public void ApplyPrivacyMode()
    {
        bool active = IsEffectivelyPrivate;
        bool flagged = _manager.Settings.PrivacyMode || Config.IsPrivate;

        PrivacyGlyph.Visibility = flagged ? Visibility.Visible : Visibility.Collapsed;
        PrivacyOverlay.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        ItemsList.Effect = active ? new BlurEffect { Radius = 12, KernelType = KernelType.Gaussian } : null;
        ItemsList.IsHitTestVisible = !active;
        UpdateTitleChrome();
    }

    private void PrivacyPeek_Click(object sender, RoutedEventArgs e)
    {
        _privacyTempPeek = true;
        ApplyPrivacyMode();
    }

    private void PrivateFence_Click(object sender, RoutedEventArgs e)
    {
        Config.IsPrivate = PrivateFenceItem.IsChecked;
        _privacyTempPeek = false;
        ApplyPrivacyMode();
        _manager.RequestSave();
    }

    // ================================================================ Başlık Görünürlüğü, Hizalama, Köşeler & Renkler

    public TitleVisibilityMode EffectiveTitleVisibility =>
        Config.TitleVisibility ?? _manager.Settings.DefaultTitleVisibility;

    public void ApplyTitleStyle(bool? hoveredOverride = null)
    {
        TitleText.HorizontalAlignment = Config.TitleAlignment switch
        {
            TitleAlignmentMode.Left => HorizontalAlignment.Left,
            TitleAlignmentMode.Right => HorizontalAlignment.Right,
            _ => HorizontalAlignment.Center,
        };

        TitleVisibilityMode mode = EffectiveTitleVisibility;
        bool hovered = hoveredOverride ?? IsCursorInsideWindow();
        bool forceShow = Config.IsRolledUp || _renaming || _manager.IsPeekActive;

        if (mode == TitleVisibilityMode.Hidden && !forceShow)
        {
            TitleBar.Background = Brushes.Transparent;
            TitleText.Visibility = Visibility.Collapsed;
            TitleActionsPanel.Visibility = hovered ? Visibility.Visible : Visibility.Collapsed;
        }
        else if (mode == TitleVisibilityMode.OnHover && !forceShow && !hovered)
        {
            TitleBar.Background = Brushes.Transparent;
            TitleText.Visibility = Visibility.Hidden;
            TitleActionsPanel.Visibility = Visibility.Collapsed;
        }
        else
        {
            TitleBar.Background = TitleBarDefaultBrush;
            if (!_renaming) TitleText.Visibility = Visibility.Visible;
            TitleActionsPanel.Visibility = Visibility.Visible;
        }
    }

    public void ApplyCornerStyle()
    {
        CornerStyle style = _manager.Settings.CornerStyle;
        double radius = style switch
        {
            CornerStyle.Sharp => 0,
            CornerStyle.SmallRounded => 4,
            _ => CornerRadiusDip,
        };

        var cr = new CornerRadius(radius);
        RootBorder.CornerRadius = cr;
        HitLayer.CornerRadius = cr;
        MergeHighlightBorder.CornerRadius = cr;
        TitleBar.CornerRadius = new CornerRadius(Math.Max(0, radius - 1), Math.Max(0, radius - 1), 0, 0);

        if (Handle != IntPtr.Zero)
        {
            WindowEffects.ApplyCorners(Handle, style);
            UpdateRoundRegion();
        }
    }

    private double CurrentCornerRadiusDip => _manager.Settings.CornerStyle switch
    {
        CornerStyle.Sharp => 0,
        CornerStyle.SmallRounded => 4,
        _ => CornerRadiusDip,
    };

    private void TitleVisibility_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag }) return;
        Config.TitleVisibility = Enum.TryParse(tag, out TitleVisibilityMode m) ? m : null;
        ApplyTitleStyle();
        _manager.RequestSave();
    }

    private void TitleAlign_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag } || !Enum.TryParse(tag, out TitleAlignmentMode align)) return;
        Config.TitleAlignment = align;
        ApplyTitleStyle();
        _manager.RequestSave();
    }

    private void CornerStyle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag } || !Enum.TryParse(tag, out CornerStyle style)) return;
        _manager.SetCornerStyle(style);
    }

    private void AppendCustomColorMenuItems()
    {
        ColorMenu.Items.Add(new Separator());

        var wallpaperItem = new MenuItem { Header = "Duvar kağıdından renk al" };
        wallpaperItem.Click += (_, _) =>
        {
            string? hex = WindowEffects.TrySampleWallpaperColor();
            if (hex is null)
            {
                ShowToast("Duvar kağıdı rengi okunamadı");
                return;
            }
            Config.BackgroundColor = hex;
            ApplyBackdrop();
            _manager.RequestSave();
            ShowToast($"Duvar kağıdı rengi uygulandı ({hex})");
        };
        ColorMenu.Items.Add(wallpaperItem);

        var customItem = new MenuItem { Header = "Özel renk (#Hex)…" };
        customItem.Click += (_, _) => Dispatcher.InvokeAsync(() =>
        {
            string? input = DialogHost.PromptText(this, "Özel Kutu Rengi", "Hex renk kodu (ör. #1B2A4A):", Config.BackgroundColor);
            if (string.IsNullOrWhiteSpace(input)) return;
            if (!input.StartsWith('#')) input = "#" + input;
            try
            {
                _ = (Color)ColorConverter.ConvertFromString(input);
                Config.BackgroundColor = input.ToUpperInvariant();
                ApplyBackdrop();
                _manager.RequestSave();
            }
            catch (FormatException)
            {
                ShowToast("Geçersiz renk kodu (ör. #1E293B)");
            }
        }, DispatcherPriority.Input);
        ColorMenu.Items.Add(customItem);
    }

    private void SyncExtendedContextMenu()
    {
        PrivateFenceItem.IsChecked = Config.IsPrivate;

        foreach (MenuItem item in ViewModeMenu.Items.OfType<MenuItem>())
            item.IsChecked = item.Tag as string == Config.ViewMode.ToString();

        foreach (MenuItem item in IconSizeMenu.Items.OfType<MenuItem>())
            item.IsChecked = item.Tag as string == Config.IconSize.ToString();

        string currentTitleVis = Config.TitleVisibility?.ToString() ?? string.Empty;
        TitleVisDefaultItem.Header = $"Varsayılan ({TitleVisibilityName(_manager.Settings.DefaultTitleVisibility)})";
        foreach (MenuItem item in TitleVisibilityMenu.Items.OfType<MenuItem>())
            item.IsChecked = (item.Tag as string ?? string.Empty) == currentTitleVis;

        foreach (MenuItem item in TitleAlignMenu.Items.OfType<MenuItem>())
            item.IsChecked = item.Tag as string == Config.TitleAlignment.ToString();

        foreach (MenuItem item in CornerStyleMenu.Items.OfType<MenuItem>())
            item.IsChecked = item.Tag as string == _manager.Settings.CornerStyle.ToString();
    }

    internal static string TitleVisibilityName(TitleVisibilityMode mode) => mode switch
    {
        TitleVisibilityMode.OnHover => "Üzerine gelince",
        TitleVisibilityMode.Hidden => "Gizli",
        _ => "Her zaman",
    };

    // ================================================================ Sekme Birleştirme Vurgusu & Kenarda Otomatik Katlama

    public void SetMergeHighlight(bool active)
    {
        MergeHighlightBorder.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Fiziksel ekran noktası bu pencerenin başlık çubuğunun içinde mi?</summary>
    public bool IsPointInTitleBar(int screenX, int screenY)
    {
        if (Handle == IntPtr.Zero || !IsVisible || _pageHidden || _fadedOut) return false;
        if (!NativeMethods.GetWindowRect(Handle, out NativeMethods.RECT r)) return false;
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleY;
        int titleBottom = r.Top + (int)Math.Round(38 * scale);
        return screenX >= r.Left && screenX <= r.Right && screenY >= r.Top && screenY <= titleBottom;
    }

    /// <summary>Ekran üst kenarına sürüklendiyse otomatik katla; kenardan uzaklaştırıldıysa aç.</summary>
    private void CheckEdgeAutoRollUp()
    {
        if (!_manager.Settings.AutoRollUpAtEdge || Handle == IntPtr.Zero) return;
        if (!NativeMethods.GetWindowRect(Handle, out NativeMethods.RECT r)) return;

        IReadOnlyList<MonitorDetails> monitors = DisplayLayout.GetMonitors();
        MonitorDetails? host = monitors.FirstOrDefault(m =>
            r.Left + r.Width / 2 >= m.Work.Left && r.Left + r.Width / 2 <= m.Work.Right
            && r.Top >= m.Work.Top - 16 && r.Top <= m.Work.Bottom);
        if (host is null) return;

        double scale = VisualTreeHelper.GetDpi(this).DpiScaleY;
        int topEdgeTolerance = (int)Math.Round(10 * scale);
        int unrollDistance = (int)Math.Round(28 * scale);

        if (Math.Abs(r.Top - host.Work.Top) <= topEdgeTolerance)
        {
            if (!Config.IsRolledUp)
            {
                _autoRolledAtEdge = true;
                ToggleRollUp();
                ShowToast("Üst kenarda otomatik katlandı");
            }
        }
        else if (_autoRolledAtEdge && Config.IsRolledUp && r.Top - host.Work.Top > unrollDistance)
        {
            _autoRolledAtEdge = false;
            ToggleRollUp();
        }
    }
}

using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using DeskFence.Models;
using DeskFence.Native;
using DeskFence.Services;
using DeskFence.ViewModels;

namespace DeskFence.Views;

/// <summary>
/// Gelişmiş kutu özellikleri: Liste Görünümü, Simge Boyutu, Anlık Arama/Filtreleme,
/// Gizlilik Modu, Başlık Görünürlüğü/Hizalaması, Köşe Stili, Duvar Kağıdı Renk Örnekleme,
/// Sekme Birleştirme Vurgusu ve Ekran Kenarında Otomatik Katlama.
/// </summary>
public partial class FenceWindow
{
    private static readonly Brush TitleBarDefaultBrush = FreezeBrush(new SolidColorBrush(Color.FromArgb(0x38, 0x00, 0x00, 0x00)));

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
        int edgeTarget = host.Work.Top + (int)Math.Round(SnapEngine.DefaultFenceGapDip * scale);
        int topEdgeTolerance = (int)Math.Round(10 * scale);
        int unrollDistance = (int)Math.Round(32 * scale);

        if (r.Top <= edgeTarget + topEdgeTolerance)
        {
            if (!Config.IsRolledUp)
            {
                _autoRolledAtEdge = true;
                ToggleRollUp();
                ShowToast("Üst kenarda otomatik katlandı");
            }
        }
        else if (_autoRolledAtEdge && Config.IsRolledUp && r.Top - edgeTarget > unrollDistance)
        {
            _autoRolledAtEdge = false;
            ToggleRollUp();
        }
    }

    // ================================================================ Canlı Animasyonlu Simge Sıralama (Android / FLIP)

    private static readonly Duration ReorderSlideDuration = TimeSpan.FromMilliseconds(200);
    private List<DesktopItemViewModel>? _liveDragItems;
    private bool _liveDragCommitted;
    private long _lastLiveShiftTick;

    private void BeginInternalDrag(List<DesktopItemViewModel> dragged)
    {
        if (_portal is not null || !string.IsNullOrWhiteSpace(_searchQuery) || dragged.Count == 0)
            return;

        _liveDragItems = dragged;
        _liveDragCommitted = false;
        _lastLiveShiftTick = 0;
        foreach (DesktopItemViewModel vm in dragged)
            vm.IsDragging = true;
    }

    private void EndInternalDrag()
    {
        if (_liveDragItems is null) return;

        foreach (DesktopItemViewModel vm in _liveDragItems)
            vm.IsDragging = false;

        bool committed = _liveDragCommitted;
        _liveDragItems = null;
        _liveDragCommitted = false;

        if (!committed)
        {
            // Sürükleme iptal edildiyse (Esc vb.) simgeleri yumuşak animasyonla eski sırasına döndür.
            Dictionary<DesktopItemViewModel, Point> before = CaptureVisualPositions();
            _manager.RefreshWindowItems(this);
            PlayFlipAnimation(before);
        }
    }

    private bool TryLiveReorderDragOver(Point pos)
    {
        if (_liveDragItems is null || _liveDragItems.Count == 0) return false;

        int targetIndex = FindLiveReorderSlot(pos);
        if (targetIndex < 0) return true;

        var dragSet = new HashSet<DesktopItemViewModel>(_liveDragItems);
        var nonDragged = new List<DesktopItemViewModel>(Items.Count);
        foreach (DesktopItemViewModel vm in Items)
        {
            if (!dragSet.Contains(vm))
                nonDragged.Add(vm);
        }

        int insertAt = Math.Clamp(targetIndex, 0, nonDragged.Count);
        var desired = new List<DesktopItemViewModel>(Items.Count);
        desired.AddRange(nonDragged.Take(insertAt));
        desired.AddRange(_liveDragItems);
        desired.AddRange(nonDragged.Skip(insertAt));

        // Sıra zaten aynıysa animasyon çalıştırma.
        bool same = desired.Count == Items.Count;
        for (int i = 0; same && i < desired.Count; i++)
            same = ReferenceEquals(desired[i], Items[i]);
        if (same) return true;

        // Sınır üzerinde mikro titreşim (ping-pong) olmasın diye kısa bekleme.
        long now = Environment.TickCount64;
        if (now - _lastLiveShiftTick < 75) return true;
        _lastLiveShiftTick = now;

        Dictionary<DesktopItemViewModel, Point> before = CaptureVisualPositions();
        SetItems(desired);
        PlayFlipAnimation(before);
        return true;
    }

    private bool TryCommitInternalDrop()
    {
        if (_liveDragItems is null) return false;
        _liveDragCommitted = true;
        _manager.CommitBucketOrder(ActiveBucket, Items.Select(i => i.FullPath).ToList());
        return true;
    }

    /// <summary>
    /// İmlecin üzerindeki hedef yuva dizinini, sürmekte olan FLIP kayma dönüşümünden bağımsız
    /// "yerleşik" düzen koordinatlarıyla bulur (animasyon ortasında titreme olmaz).
    /// </summary>
    private int FindLiveReorderSlot(Point pos)
    {
        if (Items.Count == 0) return -1;

        int closestRowIndex = -1;
        double closestRowDist = double.MaxValue;
        int closestOverall = Items.Count - 1;
        double closestOverallDist = double.MaxValue;

        for (int i = 0; i < Items.Count; i++)
        {
            if (ItemsList.ItemContainerGenerator.ContainerFromIndex(i) is not ListBoxItem c || !c.IsVisible)
                continue;

            Point origin = GetSettledOrigin(c);
            var r = new Rect(origin, c.RenderSize);
            var hit = r;
            hit.Inflate(3, 3);
            if (hit.Contains(pos))
                return i;

            double cx = r.Left + r.Width / 2;
            double cy = r.Top + r.Height / 2;
            double dx = pos.X - cx;
            double dy = pos.Y - cy;
            double dist2 = dx * dx + dy * dy;
            if (dist2 < closestOverallDist)
            {
                closestOverallDist = dist2;
                closestOverall = i;
            }

            if (pos.Y >= hit.Top && pos.Y <= hit.Bottom)
            {
                double hdist = pos.X < r.Left ? r.Left - pos.X : pos.X > r.Right ? pos.X - r.Right : 0;
                if (hdist < closestRowDist)
                {
                    closestRowDist = hdist;
                    closestRowIndex = i;
                }
            }
        }

        return closestRowIndex >= 0 ? closestRowIndex : closestOverall;
    }

    private Point GetSettledOrigin(ListBoxItem container)
    {
        Point visual = container.TranslatePoint(new Point(0, 0), ItemsList);
        if (container.RenderTransform is TranslateTransform tt)
            return new Point(visual.X - tt.X, visual.Y - tt.Y);
        return visual;
    }

    private Dictionary<DesktopItemViewModel, Point> CaptureVisualPositions()
    {
        var map = new Dictionary<DesktopItemViewModel, Point>(Items.Count);
        for (int i = 0; i < Items.Count; i++)
        {
            if (ItemsList.ItemContainerGenerator.ContainerFromIndex(i) is ListBoxItem c && c.IsVisible)
                map[Items[i]] = c.TranslatePoint(new Point(0, 0), ItemsList);
        }
        return map;
    }

    private void PlayFlipAnimation(Dictionary<DesktopItemViewModel, Point> before)
    {
        ItemsList.UpdateLayout();
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        for (int i = 0; i < Items.Count; i++)
        {
            DesktopItemViewModel vm = Items[i];
            if (!before.TryGetValue(vm, out Point oldVisual)) continue;
            if (ItemsList.ItemContainerGenerator.ContainerFromIndex(i) is not ListBoxItem c || !c.IsVisible) continue;

            Point newSettled = GetSettledOrigin(c);
            double dx = oldVisual.X - newSettled.X;
            double dy = oldVisual.Y - newSettled.Y;
            if (Math.Abs(dx) < 0.75 && Math.Abs(dy) < 0.75) continue;

            if (c.RenderTransform is not TranslateTransform tt || tt.IsFrozen)
            {
                tt = new TranslateTransform();
                c.RenderTransform = tt;
            }

            var animX = new System.Windows.Media.Animation.DoubleAnimation(dx, 0, ReorderSlideDuration)
            {
                EasingFunction = ease,
                FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop,
            };
            var animY = new System.Windows.Media.Animation.DoubleAnimation(dy, 0, ReorderSlideDuration)
            {
                EasingFunction = ease,
                FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop,
            };
            tt.X = 0;
            tt.Y = 0;
            tt.BeginAnimation(TranslateTransform.XProperty, animX, System.Windows.Media.Animation.HandoffBehavior.SnapshotAndReplace);
            tt.BeginAnimation(TranslateTransform.YProperty, animY, System.Windows.Media.Animation.HandoffBehavior.SnapshotAndReplace);
        }
    }
}

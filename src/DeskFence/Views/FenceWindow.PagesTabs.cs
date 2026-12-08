using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using DeskFence.Models;
using DeskFence.Native;

namespace DeskFence.Views;

/// <summary>
/// FenceWindow — Masaüstü Sayfaları (kaydırmalı geçiş animasyonları, Sayfaya Taşı menüsü)
/// ve Sekmeli Kutular (sekme şeridi, sürükleyip ayırma, sıralama ve dosya bırakma).
/// </summary>
public partial class FenceWindow
{
    // --- Masaüstü sayfaları durumu ----------------------------------------------------
    private const double PageSlideDistance = 64;
    private static readonly Duration PageSlideDuration = TimeSpan.FromMilliseconds(220);
    private bool _pageHidden;
    private bool _pageAnimating;

    // --- Sekme şeridi sürükleme / ayırma durumu ---------------------------------------
    private static readonly Brush ActiveTabBg = FreezeBrush(new SolidColorBrush(Color.FromArgb(0x42, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush ActiveTabBorder = FreezeBrush(new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush HoverTabBg = FreezeBrush(new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush InactiveTabFg = FreezeBrush(new SolidColorBrush(Color.FromArgb(0xB8, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush ActiveTabFg = FreezeBrush(new SolidColorBrush(Color.FromArgb(0xF8, 0xFF, 0xFF, 0xFF)));

    private FenceTabConfig? _draggingTab;
    private Point _tabDragStart;
    private bool _tabDragStarted;
    private bool _tabDetachReady;
    private int _lastTabDownTime;
    private FenceTabConfig? _lastTabDownTarget;

    // ================================================================ Masaüstü Sayfaları

    /// <summary>Animasyonsuz olarak sayfa görünürlüğünü uygular (açılış veya sayfa silme).</summary>
    public void SetPageHiddenImmediate(bool hidden)
    {
        _pageAnimating = false;
        BeginAnimation(LeftProperty, null);
        BeginAnimation(OpacityProperty, null);
        Left = Config.Left;
        Opacity = 1;
        _pageHidden = hidden;

        if (hidden)
        {
            _peekOpenTimer.Stop();
            if (_pin is not null) _pin.HideAllowed = true;
            if (IsVisible) Hide();
        }
        else if (!_fadedOut)
        {
            if (_pin is not null) _pin.HideAllowed = false;
            if (!IsVisible) Show();
            _pin?.EnsureVisibleOnDesktop();
        }
    }

    /// <summary>Sayfa değişirken Quick-Hide durumu sıfırlandı: iç bayrağı temizler.</summary>
    public void ResetQuickHideState()
    {
        _fadedOut = false;
    }

    /// <summary>Eski sayfanın kutusunu yana kaydırarak solarak gizler (direction: +1 sola kay, -1 sağa kay).</summary>
    public void SlideOutForPageSwitch(int direction, bool animate)
    {
        EndRename(commit: false);
        EndItemRename(commit: false, refocus: false);
        _peekOpenTimer.Stop();
        _pageHidden = true;

        if (_pin is not null) _pin.HideAllowed = true;
        if (!animate || !IsVisible)
        {
            SetPageHiddenImmediate(true);
            return;
        }

        _pageAnimating = true;
        double startLeft = Config.Left;
        double targetLeft = startLeft - direction * PageSlideDistance;

        var leftAnim = new DoubleAnimation(startLeft, targetLeft, PageSlideDuration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn },
            FillBehavior = FillBehavior.HoldEnd,
        };
        var opacityAnim = new DoubleAnimation(Opacity, 0, PageSlideDuration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn },
            FillBehavior = FillBehavior.HoldEnd,
        };
        opacityAnim.Completed += (_, _) =>
        {
            _pageAnimating = false;
            BeginAnimation(LeftProperty, null);
            BeginAnimation(OpacityProperty, null);
            Left = Config.Left;
            Opacity = 1;
            if (_pageHidden)
                Hide();
        };

        BeginAnimation(LeftProperty, leftAnim, HandoffBehavior.SnapshotAndReplace);
        BeginAnimation(OpacityProperty, opacityAnim, HandoffBehavior.SnapshotAndReplace);
    }

    /// <summary>Yeni sayfanın kutusunu yana kaydırarak solarak getirir (direction: +1 sağdan gel, -1 soldan gel).</summary>
    public void SlideInForPageSwitch(int direction, bool animate)
    {
        _pageHidden = false;
        if (_fadedOut && !Config.ExcludeFromQuickHide) return;

        if (_pin is not null) _pin.HideAllowed = false;
        if (!animate)
        {
            SetPageHiddenImmediate(false);
            return;
        }

        _pageAnimating = true;
        double targetLeft = Config.Left;
        double startLeft = targetLeft + direction * PageSlideDistance;

        BeginAnimation(LeftProperty, null);
        BeginAnimation(OpacityProperty, null);
        Left = startLeft;
        Opacity = 0;
        if (!IsVisible) Show();
        _pin?.EnsureVisibleOnDesktop();

        var leftAnim = new DoubleAnimation(startLeft, targetLeft, PageSlideDuration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop,
        };
        var opacityAnim = new DoubleAnimation(0, 1, PageSlideDuration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop,
        };
        opacityAnim.Completed += (_, _) =>
        {
            _pageAnimating = false;
            if (!_pageHidden)
            {
                Left = Config.Left;
                Opacity = 1;
            }
        };

        Left = targetLeft;
        Opacity = 1;
        BeginAnimation(LeftProperty, leftAnim, HandoffBehavior.SnapshotAndReplace);
        BeginAnimation(OpacityProperty, opacityAnim, HandoffBehavior.SnapshotAndReplace);
    }

    private void PopulateMoveToPageMenu()
    {
        MoveToPageMenu.Items.Clear();
        int count = _manager.PageCount;
        for (int i = 0; i < count; i++)
        {
            int idx = i;
            bool isCurrent = Config.PageIndex == idx;
            var item = new MenuItem
            {
                Header = $"{idx + 1}. {_manager.GetPageName(idx)}",
                IsChecked = isCurrent,
                IsEnabled = !isCurrent,
            };
            item.Click += (_, _) => _manager.MoveFenceToPage(this, idx, switchToTarget: false);
            MoveToPageMenu.Items.Add(item);
        }

        MoveToPageMenu.Items.Add(new Separator());
        var newPageItem = new MenuItem { Header = $"Yeni Sayfa (Sayfa {count + 1})" };
        newPageItem.Click += (_, _) => _manager.MoveFenceToNewPage(this);
        MoveToPageMenu.Items.Add(newPageItem);
    }

    // ================================================================ Sekmeli Kutular

    /// <summary>Sekme değiştiğinde / eklendiğinde / çıkarıldığında içerik kaynağını ve sekme şeridini yeniler.</summary>
    public void RefreshTabsAndContent()
    {
        EndRename(commit: false);
        EndItemRename(commit: false, refocus: false);
        CloseSearch();
        ItemsList.UnselectAll();
        _scroll ??= ItemsList.Template?.FindName("PART_Scroll", ItemsList) as ScrollViewer;
        _scroll?.ScrollToTop();

        DetachPortal();
        Items.Clear();

        if (ActiveBucket.IsFolderPortal)
            AttachPortal();
        else
            _manager.RefreshWindowItems(this);

        if (!Config.IsRolledUp)
            MinHeight = EffectiveOpenMinHeight;

        RefreshTabsUI();
        UpdateTitleChrome();
        UpdateEmptyHint();
    }

    /// <summary>Yalnızca sekme şeridindeki başlıkları/seçimi yeniler.</summary>
    public void RefreshTabsUI()
    {
        if (!Config.IsTabbed)
        {
            TabStripBar.Visibility = Visibility.Collapsed;
            TabsPanel.Children.Clear();
            return;
        }

        TabStripBar.Visibility = Visibility.Visible;
        TabsPanel.Children.Clear();

        int activeIdx = Math.Clamp(Config.ActiveTabIndex, 0, Config.Tabs.Count - 1);
        for (int i = 0; i < Config.Tabs.Count; i++)
        {
            int tabIndex = i;
            FenceTabConfig tab = Config.Tabs[i];
            bool isActive = i == activeIdx;

            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (tab.IsFolderPortal)
            {
                row.Children.Add(new TextBlock
                {
                    Text = "\uE8B7",
                    FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                    FontSize = 11,
                    Foreground = isActive ? ActiveTabFg : InactiveTabFg,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 5, 0),
                });
            }
            row.Children.Add(new TextBlock
            {
                Text = tab.Title,
                FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
                FontSize = 11.5,
                FontWeight = isActive ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = isActive ? ActiveTabFg : InactiveTabFg,
                VerticalAlignment = VerticalAlignment.Center,
                MaxWidth = 120,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });

            var pill = new Border
            {
                Tag = tab,
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(8, 3, 8, 3),
                Margin = new Thickness(0, 0, 4, 0),
                Background = isActive ? ActiveTabBg : Brushes.Transparent,
                BorderBrush = isActive ? ActiveTabBorder : Brushes.Transparent,
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                AllowDrop = true,
                ToolTip = tab.IsFolderPortal && !string.IsNullOrEmpty(tab.PortalPath)
                    ? $"{tab.Title}\n{tab.PortalPath}\n(Dışarı sürükle: ayrı kutu yap)"
                    : $"{tab.Title}\n(Çift tık: adlandır · Dışarı sürükle: ayrı kutu yap)",
                Child = row,
            };

            pill.MouseEnter += (_, _) =>
            {
                if (!isActive) pill.Background = HoverTabBg;
            };
            pill.MouseLeave += (_, _) =>
            {
                if (!isActive) pill.Background = Brushes.Transparent;
            };
            pill.MouseLeftButtonDown += (s, e) => TabPill_MouseLeftButtonDown(tab, tabIndex, e);
            pill.MouseRightButtonUp += (s, e) =>
            {
                e.Handled = true;
                ShowTabContextMenu(pill, tab, tabIndex);
            };

            // Dosya sürüklerken pasif sekmenin üstüne gelince o sekmeye geç.
            pill.DragEnter += (s, e) =>
            {
                if (TryGetDroppedPaths(e.Data, out _))
                {
                    if (!isActive)
                        _manager.SwitchTab(this, tabIndex);
                }
            };

            TabsPanel.Children.Add(pill);
        }
    }

    private void TabPill_MouseLeftButtonDown(FenceTabConfig tab, int tabIndex, MouseButtonEventArgs e)
    {
        e.Handled = true;

        int elapsed = unchecked(e.Timestamp - _lastTabDownTime);
        bool isDouble = _lastTabDownTime != 0
            && ReferenceEquals(_lastTabDownTarget, tab)
            && elapsed >= 0 && elapsed <= NativeMethods.GetDoubleClickTime();

        if (isDouble)
        {
            _lastTabDownTime = 0;
            _lastTabDownTarget = null;
            _manager.SwitchTab(this, tabIndex);
            BeginRename();
            return;
        }

        _lastTabDownTime = e.Timestamp;
        _lastTabDownTarget = tab;

        _manager.SwitchTab(this, tabIndex);
        _draggingTab = tab;
        _tabDragStart = e.GetPosition(this);
        _tabDragStarted = false;
        _tabDetachReady = false;
        TabStripBar.CaptureMouse();
    }

    private void TabStripBar_MouseMove(object sender, MouseEventArgs e)
    {
        if (_draggingTab is null || e.LeftButton != MouseButtonState.Pressed) return;

        Point pos = e.GetPosition(this);
        Vector delta = pos - _tabDragStart;

        if (!_tabDragStarted)
        {
            if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance
                && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)
                return;
            _tabDragStarted = true;
        }

        // Sekme şeridinden belirgin biçimde uzaklaştıysa veya pencere dışına çıktıysa "ayrı kutu olarak çıkar" modu.
        Rect stripBounds = TabStripBar.TransformToAncestor(this).TransformBounds(new Rect(TabStripBar.RenderSize));
        bool outsideStrip = pos.Y < stripBounds.Top - 24 || pos.Y > stripBounds.Bottom + 32
                            || pos.X < -20 || pos.X > ActualWidth + 20;
        _tabDetachReady = outsideStrip;
        Mouse.OverrideCursor = outsideStrip ? Cursors.SizeAll : Cursors.Hand;
    }

    private void TabStripBar_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_draggingTab is not FenceTabConfig tab) return;

        bool wasDragging = _tabDragStarted;
        bool detach = _tabDetachReady;
        _draggingTab = null;
        _tabDragStarted = false;
        _tabDetachReady = false;
        Mouse.OverrideCursor = null;
        if (TabStripBar.IsMouseCaptured) TabStripBar.ReleaseMouseCapture();

        if (!wasDragging) return;

        if (detach)
        {
            Point screenPx = PointToScreen(e.GetPosition(this));
            DpiScale dpi = VisualTreeHelper.GetDpi(this);
            double dipX = screenPx.X / dpi.DpiScaleX - ActualWidth / 2;
            double dipY = screenPx.Y / dpi.DpiScaleY - 16;
            _manager.DetachTab(this, tab, dipX, dipY);
            return;
        }

        // Sekme şeridi içinde yatay sürükleme: sekmeyi yeni sıraya taşı.
        Point stripPos = e.GetPosition(TabsPanel);
        int fromIdx = Config.Tabs.IndexOf(tab);
        if (fromIdx < 0) return;

        int targetIdx = Config.Tabs.Count - 1;
        for (int i = 0; i < TabsPanel.Children.Count; i++)
        {
            if (TabsPanel.Children[i] is FrameworkElement el)
            {
                Rect r = el.TransformToAncestor(TabsPanel).TransformBounds(new Rect(el.RenderSize));
                if (stripPos.X < r.Left + r.Width / 2)
                {
                    targetIdx = i;
                    break;
                }
            }
        }
        if (targetIdx != fromIdx)
            _manager.ReorderTab(this, fromIdx, targetIdx);
    }

    private void TabStripBar_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (_draggingTab is null) return;
        _draggingTab = null;
        _tabDragStarted = false;
        _tabDetachReady = false;
        Mouse.OverrideCursor = null;
    }

    private void ShowTabContextMenu(Border pill, FenceTabConfig tab, int tabIndex)
    {
        var menu = new ContextMenu { PlacementTarget = pill };

        var rename = new MenuItem { Header = "Sekmeyi Yeniden Adlandır" };
        rename.Click += (_, _) =>
        {
            _manager.SwitchTab(this, tabIndex);
            Dispatcher.InvokeAsync(BeginRename, DispatcherPriority.Input);
        };
        menu.Items.Add(rename);

        var detach = new MenuItem { Header = "Ayrı Kutu Olarak Çıkar" };
        detach.Click += (_, _) => _manager.DetachTab(this, tab, Left + 28, Top + 28);
        menu.Items.Add(detach);

        menu.Items.Add(new Separator());

        var close = new MenuItem
        {
            Header = tab.IsFolderPortal ? "Portal Sekmesini Kapat (klasöre dokunulmaz)" : "Sekmeyi Kapat",
            IsEnabled = _manager.CanDeleteTab(tab),
        };
        close.Click += (_, _) => _manager.DeleteTab(this, tab);
        menu.Items.Add(close);

        _itemMenuOpen = true;
        menu.Closed += (_, _) => _itemMenuOpen = false;
        menu.IsOpen = true;
    }

    private void TabScrollViewer_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Alt) return; // Alt+Tekerlek sayfa değiştirir.
        TabScrollViewer.ScrollToHorizontalOffset(TabScrollViewer.HorizontalOffset - e.Delta * 0.4);
        e.Handled = true;
    }

    private void AddTabButton_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu
        {
            PlacementTarget = AddTabButton,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
        };

        var normal = new MenuItem { Header = "Normal Sekme Ekle" };
        normal.Click += (_, _) => Dispatcher.InvokeAsync(() => _manager.AddNormalTab(this), DispatcherPriority.Input);
        menu.Items.Add(normal);

        var portal = new MenuItem { Header = "Klasör Portalı Sekmesi Ekle…" };
        portal.Click += (_, _) => Dispatcher.InvokeAsync(() => _manager.AddPortalTab(this), DispatcherPriority.Input);
        menu.Items.Add(portal);

        _itemMenuOpen = true;
        menu.Closed += (_, _) => _itemMenuOpen = false;
        menu.IsOpen = true;
    }

    private void AddNormalTab_Click(object sender, RoutedEventArgs e) =>
        Dispatcher.InvokeAsync(() => _manager.AddNormalTab(this), DispatcherPriority.Input);

    private void AddPortalTab_Click(object sender, RoutedEventArgs e) =>
        Dispatcher.InvokeAsync(() => _manager.AddPortalTab(this), DispatcherPriority.Input);

    private static Brush FreezeBrush(SolidColorBrush b)
    {
        b.Freeze();
        return b;
    }
}

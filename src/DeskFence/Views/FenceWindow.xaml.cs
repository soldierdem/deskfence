using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;
using System.Windows.Threading;
using DeskFence.Models;
using DeskFence.Native;
using DeskFence.Services;
using DeskFence.ViewModels;

namespace DeskFence.Views;

public partial class FenceWindow : Window
{
    private const double CornerRadiusDip = 8;

    /// <summary>Katlı kutunun yüksekliği = başlık çubuğu.</summary>
    private const double RolledHeight = 32;
    private const double OpenMinHeight = 72;
    private double EffectiveOpenMinHeight => Config.IsTabbed ? 98 : OpenMinHeight;
    private static readonly Duration RollDuration = TimeSpan.FromMilliseconds(180);
    private static readonly Duration FadeDuration = TimeSpan.FromMilliseconds(200);
    private const double AutoScrollMargin = 24;
    private const double AutoScrollStep = 14;
    private static readonly Color FrameBorderColor = Color.FromRgb(0x28, 0x28, 0x28);

    /// <summary>Hızlı renk paleti (koyu tonlar: beyaz etiketler her zaman okunur kalır).</summary>
    private static readonly (string Name, string Hex)[] Palette =
    {
        ("Koyu", "#1E1E1E"),
        ("Grafit", "#3A3F44"),
        ("Gece mavisi", "#1B2A4A"),
        ("Okyanus", "#0F4C5C"),
        ("Orman", "#1E4D2B"),
        ("Mor", "#3B1F5C"),
        ("Bordo", "#5C1F2A"),
        ("Kahve", "#4A3426"),
    };

    private readonly FenceManager _manager;
    private DesktopPin? _pin;
    private bool _inSizeMove;
    private bool _syncingMenu;
    private bool _renaming;

    // Sürükleme kaynağı durumu
    private Point? _dragStart;
    private DesktopItemViewModel? _pressedItem;
    private bool _deferSelection;

    // Bırakma hedefi durumu
    private InsertionAdorner? _insertion;
    private ScrollViewer? _scroll;

    // Roll-up / geçici açılma (peek)
    private readonly DispatcherTimer _peekOpenTimer = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private readonly DispatcherTimer _peekCloseTimer = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private bool _peeking;
    private bool _dragSourceActive;
    private int _lastTitleDownTime;
    private Point _lastTitleDownPoint;

    // Quick-Hide
    private bool _fadedOut;

    // Görünürlük modları (Fareyle belirme / Bukalemun)
    private static readonly Duration RevealDuration = TimeSpan.FromMilliseconds(150);
    private static readonly Duration ConcealDuration = TimeSpan.FromMilliseconds(260);
    private readonly DispatcherTimer _concealTimer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private bool _concealed;
    private SolidColorBrush? _tintBrush;

    // Yapışma: taşıma/boyutlandırma boyunca hedefler
    private SnapContext? _snapContext;

    // Son WM_MOVING/WM_SIZING önerisi ve verdiğimiz yanıt. Fare bırakılınca Windows aynı dikdörtgenle
    // son bir ileti daha gönderir; o anda Alt çoktan bırakılmış olabilir. İmleç kıpırdamadıysa
    // önceki kararı tekrarlarız ki "Alt ile yapışmadan bırak" güvenilir çalışsın.
    private SnapRect? _lastProposed;
    private SnapRect _lastSnapped;

    // Klasör Portalı (yalnızca portal kutularında)
    private FolderPortalSource? _portal;

    // Simge menüsü / satır içi yeniden adlandırma
    private bool _itemMenuOpen;
    private DesktopItemViewModel? _renamingItem;
    private TextBox? _itemEditor;
    private string _renameSuffix = string.Empty;
    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(2.5) };

    public FenceWindow(FenceConfig config, FenceManager manager)
    {
        InitializeComponent();

        Config = config;
        _manager = manager;

        Left = config.Left;
        Top = config.Top;
        Width = Math.Max(MinWidth, config.Width);
        Height = Math.Max(EffectiveOpenMinHeight, config.Height);
        TitleText.Text = ActiveBucket.Title;

        // Win11'de kenarlığı ve köşe yuvarlamayı DWM çizer; WPF kenarlığı çift çizgi olmasın.
        if (WindowEffects.IsWindows11)
            RootBorder.BorderThickness = new Thickness(0);

        _peekOpenTimer.Tick += PeekOpenTimer_Tick;
        _peekCloseTimer.Tick += PeekCloseTimer_Tick;
        _concealTimer.Tick += ConcealTimer_Tick;
        if (config.IsRolledUp)
        {
            MinHeight = RolledHeight;
            Height = RolledHeight; // Config.Height açık yüksekliği saklamaya devam eder.
        }
        else
        {
            MinHeight = EffectiveOpenMinHeight;
        }

        BuildColorMenu();
        AppendCustomColorMenuItems();
        ApplyViewMode();
        ApplyCornerStyle();
        ApplyTint(manager.Settings.Backdrop);
        ItemsList.ItemsSource = Items;

        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            Toast.Visibility = Visibility.Collapsed;
        };

        if (ActiveBucket.IsFolderPortal)
            AttachPortal();
        ApplyLockVisuals();
        RefreshTabsUI();
        ApplyPrivacyMode();
        ApplyTitleStyle(hoveredOverride: false);
        UpdateTitleChrome();
        UpdateEmptyHint();
    }

    /// <summary>Etkin sekme (veya tek sekmeli kutu) bir Klasör Portalı mı?</summary>
    public bool IsPortal => _portal is not null;

    public FenceConfig Config { get; }

    /// <summary>Bu kutuda şu anda görüntülenen etkin içerik birimi (tek sekmelide Config, sekmelide etkin sekme).</summary>
    public IFenceBucket ActiveBucket => Config.ActiveBucket;

    /// <summary>Bu kutuda gösterilen masaüstü öğeleri (Config.ItemPaths sırasıyla).</summary>
    public ObservableCollection<DesktopItemViewModel> Items { get; } = new();

    public bool ClosedIntentionally { get; private set; }

    public IntPtr Handle => _pin?.Handle ?? IntPtr.Zero;

    /// <summary>
    /// Gösterilen öğeleri hedef listeyle eşitler. Koleksiyon yeniden kurulmaz; yalnızca fark uygulanır,
    /// böylece seçim, kaydırma konumu ve yüklenmiş ikonlar korunur ve ekran titremez.
    /// </summary>
    public void SetItems(IReadOnlyList<DesktopItemViewModel> target)
    {
        var keep = new HashSet<DesktopItemViewModel>(target);
        for (int i = Items.Count - 1; i >= 0; i--)
        {
            if (!keep.Contains(Items[i]))
                Items.RemoveAt(i);
        }

        for (int i = 0; i < target.Count; i++)
        {
            if (i < Items.Count && ReferenceEquals(Items[i], target[i]))
                continue;

            int existing = Items.IndexOf(target[i]);
            if (existing >= 0)
                Items.Move(existing, i);
            else
                Items.Insert(i, target[i]);
        }
    }

    // ================================================================ Yaşam döngüsü

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        var source = (HwndSource)PresentationSource.FromVisual(this)!;
        source.CompositionTarget!.BackgroundColor = Colors.Transparent;

        _pin = new DesktopPin(source);
        _pin.SizeMoveStarted += OnSizeMoveStarted;
        _pin.SizeMoveEnded += OnSizeMoveEnded;
        _pin.Attach();
        source.AddHook(SnapAndLockHook);

        WindowEffects.ApplyFrame(source.Handle, FrameBorderColor, _manager.Settings.CornerStyle);
        ApplyBackdrop();
        UpdateRoundRegion();
        ApplyResizeBorders();
        Dispatcher.InvokeAsync(ApplyVisibilityMode, DispatcherPriority.Loaded);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Alt+F4 vb. ile kazara kapanmayı engelle; yalnızca menüden/çıkışta kapanır.
        if (!ClosedIntentionally && !_manager.IsShuttingDown)
            e.Cancel = true;

        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        DetachPortal();
        _toastTimer.Stop();
        _concealTimer.Stop();
        _pin?.Dispose();
        _pin = null;
        base.OnClosed(e);
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        if (WindowState != WindowState.Normal)
            WindowState = WindowState.Normal; // Kutu asla küçülmez/büyümez.
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        UpdateRoundRegion();
    }

    public void CloseIntentionally()
    {
        ClosedIntentionally = true;
        _peekOpenTimer.Stop();
        _peekCloseTimer.Stop();
        if (_pin is not null) _pin.HideAllowed = true;
        Close();
    }

    public void EnsureVisibleOnDesktop()
    {
        if (!_fadedOut && !_pageHidden) // Quick-Hide veya başka sayfada gizliyse Win+D vb. geri getirmesin.
            _pin?.EnsureVisibleOnDesktop();
    }

    // ================================================================ Görünüm

    /// <summary>Genel ayara göre arka plan malzemesini uygular (sürükleme sırasında hafifletir).</summary>
    public void ApplyBackdrop()
    {
        if (Handle == IntPtr.Zero) return;

        BackdropMode mode = _manager.Settings.Backdrop;
        if (_inSizeMove && _manager.Settings.ReduceBlurWhileDragging && mode == BackdropMode.Acrylic)
            mode = BackdropMode.Blur;

        // Windows saydamlık efektleri kapalıysa akrilik/blur opak düz renk olur: saydam koyuya düş.
        if (mode != BackdropMode.Transparent && !WindowEffects.IsSystemTransparencyEnabled())
            mode = BackdropMode.Transparent;

        Color c = TintColor;
        var acrylicTint = Color.FromArgb(ToAlpha(Config.Opacity), c.R, c.G, c.B);

        // Kutu gizlenmiş/soluklaşmışken (görünürlük modları) bulanıklık duvar kağıdını örtmesin.
        BackdropMode applied = _concealed ? BackdropMode.Transparent : mode;
        if (!WindowEffects.SetBackdrop(Handle, applied, acrylicTint))
            mode = BackdropMode.Transparent; // API yoksa koyu saydam fallback.
        WindowEffects.SetBorderVisible(Handle, !_concealed, FrameBorderColor);

        ApplyTint(mode);
    }

    private static byte ToAlpha(double opacity) => (byte)Math.Round(Math.Clamp(opacity, 0, 1) * 255);

    private Color TintColor
    {
        get
        {
            try
            {
                return (Color)ColorConverter.ConvertFromString(Config.BackgroundColor);
            }
            catch (FormatException)
            {
                return Color.FromRgb(0x1E, 0x1E, 0x1E);
            }
        }
    }

    private void ApplyTint(BackdropMode mode)
    {
        double opacity = mode switch
        {
            // Akrilikte tonu DWM çizer; WPF katmanı da kutuya daha koyu, mat derinlik katar.
            BackdropMode.Acrylic => Math.Clamp(Config.Opacity * 0.45, 0.14, 0.45),
            // Blur / saydam koyu: kaydırıcıdaki değer doğrudan görünen opaklıktır.
            // Alt sınır: katmanlı pencerede alfa=0 olan pikseller tıklamayı geçirir.
            _ => Math.Clamp(Config.Opacity, 0.05, 1),
        };

        Color c = TintColor;
        // Dondurulmaz: "Fareyle belirme" modunda opaklığı canlandırılır.
        _tintBrush = new SolidColorBrush(Color.FromArgb(ToAlpha(opacity), c.R, c.G, c.B))
        {
            Opacity = _concealed && EffectiveVisibilityMode == FenceVisibilityMode.HoverReveal ? 0 : 1,
        };
        RootBorder.Background = _tintBrush;
    }

    /// <summary>Etiket yazı boyutunu ve ona bağlı simge genişliği/satır yüksekliğini uygular.</summary>
    private void ApplyFontSize()
    {
        double fs = Math.Clamp(Config.FontSize, 8, 24);
        double line = Math.Ceiling(fs * 1.34);

        ItemsList.FontSize = fs;
        Resources["ItemLineHeight"] = line;
        Resources["ItemTextMaxHeight"] = line * 2; // En fazla 2 satır
        ApplyIconSizeResources();
    }

    private void UpdateRoundRegion()
    {
        if (Handle == IntPtr.Zero || WindowEffects.IsWindows11) return;
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        WindowEffects.ApplyRoundRegion(Handle, (int)Math.Round(CurrentCornerRadiusDip * scale));
    }

    // ================================================================ Başlık: taşıma / yeniden adlandırma

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_renaming) return;

        // Çift tıklamayı kendimiz algılıyoruz: ilk tıktaki DragMove sistemin taşıma döngüsüne girer
        // ve fare bırakılışını yutar; WPF'in ClickCount değeri bu durumda güvenilir değildir.
        Point p = e.GetPosition(this);
        int elapsed = unchecked(e.Timestamp - _lastTitleDownTime);
        bool isDouble = _lastTitleDownTime != 0
            && elapsed >= 0 && elapsed <= NativeMethods.GetDoubleClickTime()
            && Math.Abs(p.X - _lastTitleDownPoint.X) <= SystemParameters.MinimumHorizontalDragDistance * 2
            && Math.Abs(p.Y - _lastTitleDownPoint.Y) <= SystemParameters.MinimumVerticalDragDistance * 2;

        if (isDouble)
        {
            _lastTitleDownTime = 0;
            ToggleRollUp();
            e.Handled = true;
            return;
        }

        _lastTitleDownTime = e.Timestamp;
        _lastTitleDownPoint = p;
        if (e.ButtonState == MouseButtonState.Pressed && !_manager.Settings.LockFences)
            DragMove(); // Kilitliyken taşınmaz (çift tıkla katlama yine çalışır).
    }

    /// <summary>Başlığı (veya etkin sekme adını) satır içinde düzenlemeye başlar (Enter: kaydet, Esc: vazgeç).</summary>
    public void BeginRename()
    {
        if (_renaming) return;
        _renaming = true;

        TitleEditor.Text = ActiveBucket.Title;
        ApplyTitleStyle(hoveredOverride: true);
        TitleText.Visibility = Visibility.Hidden;
        TitleEditor.Visibility = Visibility.Visible;

        // Masaüstü katmanındaki pencere klavye girdisi alabilmek için etkinleşmeli (z-sırası yine en altta kalır).
        Activate();
        TitleEditor.Focus();
        Keyboard.Focus(TitleEditor);
        TitleEditor.SelectAll();
    }

    /// <summary>Yeni oluşturulan pencere görünür olduktan sonra yeniden adlandırmayı başlatır.</summary>
    public void BeginRenameWhenReady()
    {
        if (IsLoaded)
        {
            Dispatcher.InvokeAsync(BeginRename, DispatcherPriority.Input);
            return;
        }

        void OnLoaded(object? s, RoutedEventArgs e)
        {
            Loaded -= OnLoaded;
            Dispatcher.InvokeAsync(BeginRename, DispatcherPriority.ContextIdle);
        }
        Loaded += OnLoaded;
    }

    private void EndRename(bool commit)
    {
        if (!_renaming) return;
        _renaming = false;

        if (commit)
            _manager.RenameBucket(this, ActiveBucket, TitleEditor.Text);

        TitleEditor.Visibility = Visibility.Collapsed;
        UpdateTitleChrome();
        ApplyTitleStyle();
    }

    private void TitleEditor_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            EndRename(commit: true);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            EndRename(commit: false);
            e.Handled = true;
        }
    }

    private void TitleEditor_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => EndRename(commit: true);

    // ================================================================ Pencere taşıma/boyutlandırma

    private void OnSizeMoveStarted(object? sender, EventArgs e)
    {
        _inSizeMove = true;
        _snapContext = _manager.CreateSnapContext(this);
        _lastProposed = null;
        if (_manager.Settings.ReduceBlurWhileDragging)
            ApplyBackdrop();
    }

    private void OnSizeMoveEnded(object? sender, EventArgs e)
    {
        _inSizeMove = false;
        _snapContext = null;
        if (_manager.Settings.ReduceBlurWhileDragging)
            ApplyBackdrop();

        // Başka bir kutunun başlığına sürüklendiyse sekme olarak birleştir.
        if (_manager.TryCompleteMerge(this))
            return;

        Config.Left = Left;
        Config.Top = Top;
        Config.Width = ActualWidth;
        if (!Config.IsRolledUp) // Katlıyken Config.Height açık yüksekliği korur.
            Config.Height = ActualHeight;
        CheckEdgeAutoRollUp();
        _manager.RequestSave();
    }

    // ================================================================ Simge ızgarası: açma / seçim

    private void Item_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        if (e.OriginalSource is DependencyObject d && FindAncestor<TextBox>(d) is not null) return; // Ad düzenleniyor.
        if (sender is ListBoxItem { DataContext: DesktopItemViewModel item })
        {
            OpenItems(new[] { item });
            e.Handled = true;
        }
    }

    /// <summary>Çift tık / Enter / menüde "Aç": portalda tek bir klasör kutunun içinde açılır.</summary>
    private void OpenItems(IReadOnlyList<DesktopItemViewModel> items)
    {
        if (items.Count == 0) return;
        if (_portal is not null && items.Count == 1 && items[0].Item.IsFolder)
        {
            _portal.Navigate(items[0].FullPath);
            return;
        }
        ShellLauncher.Open(items.Select(i => i.FullPath).ToList());
        _manager.EndPeek("simge açıldı");
    }

    private void ItemsList_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is TextBox) return; // Satır içi düzenleyici kendi tuşlarını işler.

        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        ModifierKeys mods = Keyboard.Modifiers;
        List<DesktopItemViewModel> selected = SelectedInDisplayOrder();
        IReadOnlyList<string> paths = selected.Select(i => i.FullPath).ToList();
        bool anyVirtual = paths.Any(DesktopService.IsVirtualShellPath);

        switch (key)
        {
            case Key.Enter when mods == ModifierKeys.Alt && paths.Count > 0 && !anyVirtual:
                ShellFileActions.ShowProperties(paths, Handle);
                break;
            case Key.Enter when mods == ModifierKeys.None && selected.Count > 0:
                OpenItems(selected);
                break;
            case Key.F2 when selected.Count == 1 && !anyVirtual:
                BeginItemRename(selected[0]);
                break;
            case Key.Delete when paths.Count > 0 && !anyVirtual:
                _ = RecycleAsync(paths);
                break;
            case Key.C when mods == ModifierKeys.Control && paths.Count > 0 && !anyVirtual:
                ShellFileActions.CopyToClipboard(paths);
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private static async Task RecycleAsync(IReadOnlyList<string> paths)
    {
        try
        {
            await ShellFileActions.RecycleAsync(paths);
        }
        catch (Exception ex)
        {
            Logger.Error("Geri Dönüşüm Kutusu'na taşınamadı.", ex);
            MessageBox.Show($"Öğeler Geri Dönüşüm Kutusu'na taşınamadı.\n\n{ex.Message}", "DeskFence",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>
    /// Portal gezinme tuşları: Backspace / Alt+Sol üst klasör, F5 yenile. Önizleme aşamasında işlenir:
    /// Alt+ok tuşları normal KeyDown'a ulaşmadan WPF tarafından tüketilir. Metin düzenlenirken dokunulmaz.
    /// </summary>
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key == Key.Escape && !e.Handled && _manager.IsPeekActive && Keyboard.FocusedElement is not TextBox)
        {
            _manager.EndPeek("Esc");
            e.Handled = true;
            return;
        }
        if (e.Handled || Keyboard.FocusedElement is TextBox) return;

        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        ModifierKeys mods = Keyboard.Modifiers;

        if (key == Key.F && mods == ModifierKeys.Control)
        {
            OpenSearch();
            e.Handled = true;
            return;
        }

        if (key == Key.Left && mods == ModifierKeys.Alt)
        {
            if (_portal?.CanGoBack == true)
                _portal.GoBack();
            else if (_manager.Settings.PageSwitchEnabled && _manager.PageCount > 1)
                _manager.SwitchPageRelative(-1);
            else
                return;
            e.Handled = true;
            return;
        }
        if (key == Key.Right && mods == ModifierKeys.Alt)
        {
            if (_manager.Settings.PageSwitchEnabled && _manager.PageCount > 1)
            {
                _manager.SwitchPageRelative(1);
                e.Handled = true;
            }
            return;
        }

        if (_portal is null) return;

        if ((key == Key.Back && mods == ModifierKeys.None) || key == Key.BrowserBack)
        {
            _portal.GoBack();
            e.Handled = true;
        }
        else if (key == Key.F5 && mods == ModifierKeys.None)
        {
            _portal.Refresh();
            e.Handled = true;
        }
    }

    /// <summary>Farenin "geri" tuşu (XButton1) portalda üst klasöre döner.</summary>
    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseDown(e);
        if (e.ChangedButton == MouseButton.XButton1 && _portal?.CanGoBack == true)
        {
            _portal.GoBack();
            e.Handled = true;
        }
    }

    private List<DesktopItemViewModel> SelectedInDisplayOrder()
    {
        var selected = new HashSet<object>(ItemsList.SelectedItems.Cast<object>());
        return Items.Where(selected.Contains).ToList();
    }

    // ================================================================ Sürükleme kaynağı

    private void ItemsList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragStart = null;
        _pressedItem = null;
        _deferSelection = false;

        if (e.OriginalSource is not DependencyObject source) return;
        if (FindAncestor<ScrollBar>(source) is not null) return;
        if (FindAncestor<TextBox>(source) is not null) return; // Ad düzenleyicide metin seçimi sürükleme başlatmasın.

        ListBoxItem? container = FindAncestor<ListBoxItem>(source);
        if (container is null)
        {
            // Boş alana tıklama: seçimi temizle (Explorer davranışı).
            ItemsList.UnselectAll();
            ItemsList.Focus();
            return;
        }

        _dragStart = e.GetPosition(ItemsList);
        _pressedItem = container.DataContext as DesktopItemViewModel;

        // Çoklu seçimin içindeki bir öğeye basıldıysa seçimi hemen daraltma: kullanıcı
        // hepsini birden sürüklemek istiyor olabilir. Sürükleme olmazsa fare bırakılınca daralt.
        if (e.ClickCount == 1
            && container.IsSelected
            && ItemsList.SelectedItems.Count > 1
            && Keyboard.Modifiers == ModifierKeys.None)
        {
            _deferSelection = true;
            container.Focus();
            e.Handled = true;
        }
    }

    private void ItemsList_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragStart is null || _pressedItem is null || e.LeftButton != MouseButtonState.Pressed)
            return;

        Vector delta = e.GetPosition(ItemsList) - _dragStart.Value;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;

        DesktopItemViewModel pressed = _pressedItem;
        _dragStart = null;
        _pressedItem = null;
        _deferSelection = false;

        if (!ItemsList.SelectedItems.Contains(pressed))
        {
            ItemsList.SelectedItems.Clear();
            ItemsList.SelectedItems.Add(pressed);
        }

        List<DesktopItemViewModel> draggedItems = SelectedInDisplayOrder();
        string[] paths = draggedItems.Select(i => i.FullPath).ToArray();

        // Standart CF_HDROP: başka kutuya, aynı kutuya, Explorer'a veya Geri Dönüşüm Kutusu'na bırakılabilir.
        var data = new DataObject(DataFormats.FileDrop, paths);
        _dragSourceActive = true; // Geçici açık (peek) kutu sürükleme sürerken kapanmasın.
        BeginInternalDrag(draggedItems);
        try
        {
            DragDrop.DoDragDrop(ItemsList, data, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);
        }
        finally
        {
            EndInternalDrag();
            _dragSourceActive = false;
        }
    }

    private void ItemsList_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_deferSelection && _pressedItem is not null)
        {
            ItemsList.SelectedItems.Clear();
            ItemsList.SelectedItems.Add(_pressedItem);
        }

        _deferSelection = false;
        _dragStart = null;
        _pressedItem = null;
    }

    // ================================================================ Bırakma hedefi

    private void Root_DragOver(object sender, DragEventArgs e)
    {
        Reveal(); // Masaüstünden sürüklerken gizli kutu görünür olsun.
        e.Handled = true;

        if (!TryGetDroppedPaths(e.Data, out string[] paths))
        {
            e.Effects = DragDropEffects.None;
            RemoveInsertion();
            return;
        }

        e.Effects = ResolveDropEffect(e, paths, out _);

        // Katlı kutunun üstünde sürükleyince kutu açılsın ki içine bırakılabilsin.
        if (Config.IsRolledUp && !_peeking && !_peekOpenTimer.IsEnabled)
            _peekOpenTimer.Start();

        Point pos = e.GetPosition(ItemsList);
        if (_portal is null && e.Effects != DragDropEffects.None)
        {
            if (TryLiveReorderDragOver(pos))
                RemoveInsertion();
            else
                UpdateInsertion(pos);
        }
        else
        {
            RemoveInsertion();
        }
        AutoScroll(pos);
    }

    private void Root_DragLeave(object sender, DragEventArgs e)
    {
        ScheduleConceal();
        // DragLeave alt öğeler arasında gezinirken de gelir; yalnızca kutudan gerçekten çıkınca temizle.
        Point p = e.GetPosition(RootBorder);
        if (p.X < 0 || p.Y < 0 || p.X >= RootBorder.ActualWidth || p.Y >= RootBorder.ActualHeight)
            RemoveInsertion();
    }

    private void Root_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        (DesktopItemViewModel? anchor, _, _) = FindInsertionPoint(e.GetPosition(ItemsList));
        RemoveInsertion();

        if (!TryGetDroppedPaths(e.Data, out string[] paths))
        {
            e.Effects = DragDropEffects.None;
            return;
        }

        DragDropEffects effect = ResolveDropEffect(e, paths, out ImportMode mode);
        if (effect == DragDropEffects.None)
        {
            e.Effects = DragDropEffects.None;
            return;
        }

        if (_portal is not null)
            _manager.HandlePortalDrop(_portal.CurrentPath, paths, mode);
        else if (!TryCommitInternalDrop())
            _manager.HandleDrop(ActiveBucket, paths, anchor?.FullPath, mode);

        // Taşımayı biz yaptık (ya da yalnızca kutu ataması değişti): kaynağa "Move" dönersek
        // Explorer kaynağı silmeye çalışabilir. Bu yüzden taşımada None, diğerlerinde gerçek etki döner.
        e.Effects = effect == DragDropEffects.Move ? DragDropEffects.None : effect;
    }

    private static bool TryGetDroppedPaths(IDataObject data, out string[] paths)
    {
        paths = Array.Empty<string>();
        try
        {
            if (data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] p && p.Length > 0)
            {
                paths = p;
                return true;
            }
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            // Bazı kaynaklar (ör. sanal öğeler) FileDrop'u ilan edip veremeyebilir.
        }
        return false;
    }

    /// <summary>
    /// Bırakma etkisini belirler.
    /// Masaüstündeki öğeler: yalnızca kutu değişir (Taşı).
    /// Dışarıdan: Explorer kuralları — aynı sürücü Taşı, farklı sürücü Kopyala;
    /// Ctrl = Kopyala, Shift = Taşı, Alt veya Ctrl+Shift = Kısayol oluştur.
    /// </summary>
    private DragDropEffects ResolveDropEffect(DragEventArgs e, string[] paths, out ImportMode mode)
    {
        string targetFolder;
        if (_portal is not null)
        {
            // Portal = gerçek klasör: Explorer'da o klasöre bırakmakla aynı. Zaten oradaysa yapılacak bir şey yok.
            if (_portal.Status != PortalStatus.Ok || FenceManager.AreAllInFolder(paths, _portal.CurrentPath))
            {
                mode = ImportMode.Move;
                return DragDropEffects.None;
            }
            targetFolder = _portal.CurrentPath;
        }
        else
        {
            if (_manager.AreAllOnDesktop(paths))
            {
                mode = ImportMode.Move;
                return FirstAllowed(e.AllowedEffects, DragDropEffects.Move, DragDropEffects.Copy, DragDropEffects.Link);
            }
            targetFolder = _manager.UserDesktopFolder;
        }

        bool ctrl = (e.KeyStates & DragDropKeyStates.ControlKey) != 0;
        bool shift = (e.KeyStates & DragDropKeyStates.ShiftKey) != 0;
        bool alt = (e.KeyStates & DragDropKeyStates.AltKey) != 0;

        if (alt || (ctrl && shift)) mode = ImportMode.Link;
        else if (ctrl) mode = ImportMode.Copy;
        else if (shift) mode = ImportMode.Move;
        else mode = IsSameVolume(paths[0], targetFolder) ? ImportMode.Move : ImportMode.Copy;

        DragDropEffects wanted = ToEffect(mode);
        if ((e.AllowedEffects & wanted) != 0)
            return wanted;

        // Kaynak bu etkiye izin vermiyor (ör. salt okunur konum): izin verilen ilkine düş.
        foreach (ImportMode fallback in new[] { ImportMode.Copy, ImportMode.Move, ImportMode.Link })
        {
            if ((e.AllowedEffects & ToEffect(fallback)) != 0)
            {
                mode = fallback;
                return ToEffect(fallback);
            }
        }
        return DragDropEffects.None;
    }

    private static DragDropEffects ToEffect(ImportMode mode) => mode switch
    {
        ImportMode.Copy => DragDropEffects.Copy,
        ImportMode.Move => DragDropEffects.Move,
        _ => DragDropEffects.Link,
    };

    private static DragDropEffects FirstAllowed(DragDropEffects allowed, params DragDropEffects[] order) =>
        order.FirstOrDefault(o => (allowed & o) != 0, DragDropEffects.None);

    private static bool IsSameVolume(string a, string b) =>
        string.Equals(Path.GetPathRoot(a), Path.GetPathRoot(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// İmlecin altındaki ekleme noktası: aynı satırda imlece en yakın simgeyi bulur, simgenin sağ
    /// yarısındaysa ondan sonrasına, sol yarısındaysa öncesine. Hiçbir satıra denk gelmiyorsa sona.
    /// </summary>
    /// <returns>Çapa (öğeler bunun önüne girer; null = sona), göstergenin çizileceği simge, sağına mı.</returns>
    private (DesktopItemViewModel? Anchor, ListBoxItem? Container, bool After) FindInsertionPoint(Point pos)
    {
        ListBoxItem? best = null, last = null;
        Rect bestRect = default;
        int bestIndex = -1;
        double bestDistance = double.MaxValue;

        for (int i = 0; i < Items.Count; i++)
        {
            if (ItemsList.ItemContainerGenerator.ContainerFromIndex(i) is not ListBoxItem c || !c.IsVisible)
                continue;

            last = c;
            Rect r = c.TransformToAncestor(ItemsList).TransformBounds(new Rect(c.RenderSize));
            r.Inflate(2, 2); // Kenar boşluklarını da say: simgeler arası boşlukta gösterge kaybolmasın.
            if (pos.Y < r.Top || pos.Y > r.Bottom)
                continue;

            double distance = pos.X < r.Left ? r.Left - pos.X : pos.X > r.Right ? pos.X - r.Right : 0;
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = c;
                bestRect = r;
                bestIndex = i;
            }
        }

        if (best is null)
            return (null, last, true); // Satırların altı/üstü veya boş alan: sona ekle.

        bool after = pos.X > bestRect.Left + bestRect.Width / 2;
        DesktopItemViewModel? anchor = after
            ? (bestIndex + 1 < Items.Count ? Items[bestIndex + 1] : null)
            : Items[bestIndex];
        return (anchor, best, after);
    }

    private void UpdateInsertion(Point pos)
    {
        (_, ListBoxItem? container, bool after) = FindInsertionPoint(pos);
        if (container is null)
        {
            RemoveInsertion();
            return;
        }

        if (_insertion is not null && ReferenceEquals(_insertion.AdornedElement, container) && _insertion.After == after)
            return;

        RemoveInsertion();
        AdornerLayer? layer = AdornerLayer.GetAdornerLayer(container);
        if (layer is null) return;
        _insertion = new InsertionAdorner(container, after);
        layer.Add(_insertion);
    }

    private void RemoveInsertion()
    {
        if (_insertion is null) return;
        AdornerLayer.GetAdornerLayer(_insertion.AdornedElement)?.Remove(_insertion);
        _insertion = null;
    }

    /// <summary>Sürüklerken kutunun üst/alt kenarına yaklaşınca kaydırır.</summary>
    private void AutoScroll(Point pos)
    {
        _scroll ??= ItemsList.Template.FindName("PART_Scroll", ItemsList) as ScrollViewer;
        if (_scroll is null) return;

        if (pos.Y >= 0 && pos.Y < AutoScrollMargin)
            _scroll.ScrollToVerticalOffset(_scroll.VerticalOffset - AutoScrollStep);
        else if (pos.Y > ItemsList.ActualHeight - AutoScrollMargin && pos.Y <= ItemsList.ActualHeight)
            _scroll.ScrollToVerticalOffset(_scroll.VerticalOffset + AutoScrollStep);
    }

    private static T? FindAncestor<T>(DependencyObject? node) where T : DependencyObject
    {
        while (node is not null)
        {
            if (node is T match) return match;
            node = node is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(node)
                : LogicalTreeHelper.GetParent(node);
        }
        return null;
    }

    // ================================================================ Roll-up (katlama) ve geçici açılma

    /// <summary>Katlı mı açık mı değiştirir; durum layout.json'a yazılır.</summary>
    public void ToggleRollUp()
    {
        _peekOpenTimer.Stop();
        _peekCloseTimer.Stop();

        if (Config.IsRolledUp)
        {
            Config.IsRolledUp = false;
            _peeking = false;
            AnimateHeight(Config.Height, () => MinHeight = EffectiveOpenMinHeight);
        }
        else
        {
            if (!HasAnimatedProperties) // Açılma animasyonu sürerken ara yükseklik kaydedilmesin.
                Config.Height = ActualHeight; // Açık yüksekliği hatırla.
            Config.IsRolledUp = true;
            _peeking = false;
            MinHeight = RolledHeight;
            AnimateHeight(RolledHeight);
        }

        ApplyResizeBorders();
        ApplyTitleStyle();
        _manager.RequestSave();
    }

    private void TitleBar_MouseEnter(object sender, MouseEventArgs e)
    {
        if (Config.IsRolledUp && !_peeking)
            _peekOpenTimer.Start(); // ~150 ms bekle: başlığın üstünden geçip giden fare kutuyu açmasın.
    }

    private void TitleBar_MouseLeave(object sender, MouseEventArgs e)
    {
        if (!_peeking)
            _peekOpenTimer.Stop();
    }

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        _peekCloseTimer.Stop();
        Reveal();
        ApplyTitleStyle(hoveredOverride: true);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_peeking)
            _peekCloseTimer.Start();
        if (_privacyTempPeek && (_manager.Settings.PrivacyMode || Config.IsPrivate))
        {
            _privacyTempPeek = false;
            ApplyPrivacyMode();
        }
        ApplyTitleStyle(hoveredOverride: false);
        ScheduleConceal();
    }

    private void PeekOpenTimer_Tick(object? sender, EventArgs e)
    {
        _peekOpenTimer.Stop();
        if (!Config.IsRolledUp || _peeking || _fadedOut) return;
        if (!IsCursorInsideWindow()) return; // Fare bu arada gitti.

        _peeking = true;
        AnimateHeight(Config.Height);
        _peekCloseTimer.Start(); // Fare kutudan çıkınca kapanacak (OnMouseLeave'i kaçırsak da).
    }

    private void PeekCloseTimer_Tick(object? sender, EventArgs e)
    {
        if (!_peeking)
        {
            _peekCloseTimer.Stop();
            return;
        }

        // Fare hâlâ üstündeyse, menü açıksa, ad düzenleniyorsa veya buradan sürükleme sürüyorsa bekle.
        bool menuOpen = RootBorder.ContextMenu?.IsOpen == true || _itemMenuOpen;
        if (IsCursorInsideWindow() || menuOpen || _renaming || _renamingItem is not null || _dragSourceActive)
            return;

        _peekCloseTimer.Stop();
        _peeking = false;
        AnimateHeight(RolledHeight);
    }

    /// <summary>Pencere yüksekliğini yumuşakça değiştirir (önceki animasyonun kaldığı yerden devralır).</summary>
    private void AnimateHeight(double to, Action? completed = null)
    {
        to = Math.Max(RolledHeight, to);
        if (to > RolledHeight)
            MinHeight = RolledHeight; // Açılırken alt sınır animasyonu kesmesin.

        var animation = new DoubleAnimation
        {
            To = to,
            Duration = RollDuration,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop,
        };
        animation.Completed += (_, _) =>
        {
            Height = to;
            completed?.Invoke();
        };

        Height = to; // Taban değer; animasyon bitince (FillBehavior.Stop) bu değer kalır.
        BeginAnimation(HeightProperty, animation, HandoffBehavior.SnapshotAndReplace);
    }

    /// <summary>Katlıyken yalnızca yatay boyutlandırma; kilitliyken hiç boyutlandırma yok.</summary>
    private void ApplyResizeBorders()
    {
        if (WindowChrome.GetWindowChrome(this) is not { } chrome) return;
        chrome.ResizeBorderThickness = _manager.Settings.LockFences ? new Thickness(0)
            : Config.IsRolledUp ? new Thickness(6, 0, 6, 0)
            : new Thickness(6);
    }

    // ================================================================ Kilit, yapışma, ekran sınırları

    /// <summary>Genel kilit ayarını uygular (boyutlandırma kenarları + başlıktaki kilit simgesi).</summary>
    public void ApplyLock()
    {
        ApplyLockVisuals();
        UpdateTitleChrome();
    }

    private void ApplyLockVisuals()
    {
        ApplyResizeBorders();
        LockGlyph.Visibility = _manager.Settings.LockFences ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// WM_MOVING / WM_SIZING: önerilen dikdörtgeni ekran ve kutu kenarlarına yapıştırır (Alt basılıyken kapalı).
    /// WM_SYSCOMMAND: kilitliyken klavyeyle taşıma/boyutlandırmayı da engeller.
    /// </summary>
    private IntPtr SnapAndLockHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case ShellTrayNativeMethods.WM_MOVING:
            case ShellTrayNativeMethods.WM_SIZING:
                bool moving = msg == ShellTrayNativeMethods.WM_MOVING;
                if (moving)
                    _manager.UpdateMergeTarget(this);
                if (_snapContext is not { } ctx)
                    break;

                var r = System.Runtime.InteropServices.Marshal.PtrToStructure<NativeMethods.RECT>(lParam);
                var proposed = new SnapRect(r.Left, r.Top, r.Right, r.Bottom);
                SnapRect snapped;
                if (_lastProposed == proposed)
                {
                    snapped = _lastSnapped;
                }
                else
                {
                    SnapEdges edges = moving ? SnapEdges.All : SnapEngine.EdgesFromSizingCode(wParam.ToInt32());
                    snapped = ShellTrayNativeMethods.IsKeyDown(ShellTrayNativeMethods.VK_MENU)
                        ? proposed
                        : SnapEngine.Snap(proposed, moving, edges, ctx.WorkAreas, ctx.Others, ctx.Tolerance, ctx.Gap);
                    _lastProposed = proposed;
                    _lastSnapped = snapped;
                }

                if (snapped != proposed)
                {
                    r.Left = snapped.Left;
                    r.Top = snapped.Top;
                    r.Right = snapped.Right;
                    r.Bottom = snapped.Bottom;
                    System.Runtime.InteropServices.Marshal.StructureToPtr(r, lParam, false);
                    handled = true;
                    return (IntPtr)1;
                }
                break;

            case NativeMethods.WM_SYSCOMMAND:
                int command = wParam.ToInt32() & 0xFFF0;
                if (_manager.Settings.LockFences && command is ShellTrayNativeMethods.SC_MOVE or ShellTrayNativeMethods.SC_SIZE)
                {
                    handled = true;
                    return IntPtr.Zero;
                }
                break;
        }
        return IntPtr.Zero;
    }

    /// <summary>Konum/boyutu Config'e yazar (Windows'un ya da bizim taşımamızdan sonra).</summary>
    public void SyncConfigFromWindow()
    {
        if (HasAnimatedProperties || _pageAnimating || !IsLoaded) return; // Animasyon ortasında ara değer yazma.
        Config.Left = Left;
        Config.Top = Top;
        Config.Width = ActualWidth;
        if (!Config.IsRolledUp)
            Config.Height = ActualHeight;
    }

    /// <summary>Yedekten gelen konum/boyutu uygular (katlıysa yükseklik açık hâl için saklanır).</summary>
    public void ApplyGeometry(double left, double top, double width, double height)
    {
        Config.Left = left;
        Config.Top = top;
        Config.Width = Math.Max(MinWidth, width);
        Config.Height = Math.Max(EffectiveOpenMinHeight, height);

        Left = left;
        Top = top;
        Width = Config.Width;
        if (!Config.IsRolledUp && !_peeking)
            Height = Config.Height;
    }

    /// <summary>
    /// Başlık çubuğu hiçbir monitörün çalışma alanında yeterince görünmüyorsa (monitör çıkarıldı,
    /// çözünürlük düştü) kutuyu en yakın monitörün içine çeker; gerekirse küçültür. Taşındıysa true.
    /// Fiziksel piksellerle çalışır: farklı ölçekli monitörlerde de doğru sonuç verir.
    /// </summary>
    public bool EnsureWindowVisible()
    {
        if (Handle == IntPtr.Zero || !NativeMethods.GetWindowRect(Handle, out NativeMethods.RECT r)) return false;

        IReadOnlyList<MonitorDetails> monitors = DisplayLayout.GetMonitors();
        if (monitors.Count == 0) return false;

        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        int titleHeight = (int)Math.Round(RolledHeight * scale);
        int minVisibleWidth = (int)Math.Round(80 * scale);
        foreach (MonitorDetails m in monitors)
        {
            int visibleW = Math.Min(r.Right, m.Work.Right) - Math.Max(r.Left, m.Work.Left);
            int visibleH = Math.Min(r.Top + titleHeight, m.Work.Bottom) - Math.Max(r.Top, m.Work.Top);
            if (visibleW >= Math.Min(minVisibleWidth, r.Right - r.Left) && visibleH >= titleHeight / 2)
                return false; // Başlık tutulabilir durumda.
        }

        var rect = r;
        IntPtr monitor = ShellTrayNativeMethods.MonitorFromRect(ref rect, ShellTrayNativeMethods.MONITOR_DEFAULTTONEAREST);
        NativeMethods.RECT work = monitors[0].Work;
        var info = new ShellTrayNativeMethods.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<ShellTrayNativeMethods.MONITORINFO>() };
        if (monitor != IntPtr.Zero && ShellTrayNativeMethods.GetMonitorInfo(monitor, ref info))
            work = info.rcWork;

        int margin = (int)Math.Round(SnapEngine.DefaultFenceGapDip * scale);
        int width = Math.Min(r.Right - r.Left, work.Right - work.Left - 2 * margin);
        int height = Math.Min(r.Bottom - r.Top, work.Bottom - work.Top - 2 * margin);
        int minX = work.Left + margin, minY = work.Top + margin;
        int x = Math.Clamp(r.Left, minX, Math.Max(minX, work.Right - margin - width));
        // Başlık ve içeriğin bir kısmı görünsün; kutunun tamamının sığması şart değil.
        int y = Math.Clamp(r.Top, minY, Math.Max(minY, work.Bottom - margin - Math.Min(height, titleHeight * 3)));

        NativeMethods.SetWindowPos(Handle, IntPtr.Zero, x, y, width, height,
            NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOOWNERZORDER);
        Logger.Info($"'{Config.Title}' görünür alana çekildi: ({r.Left},{r.Top}) → ({x},{y}).");
        return true;
    }

    private bool IsCursorInsideWindow()
    {
        if (Handle == IntPtr.Zero || !NativeMethods.GetCursorPos(out NativeMethods.POINT p)) return false;
        if (!NativeMethods.GetWindowRect(Handle, out NativeMethods.RECT r)) return false;
        return p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom;
    }

    // ================================================================ Quick-Hide (solma animasyonu)

    /// <summary>Kutuyu solarak gizler (Quick-Hide).</summary>
    public void FadeOut()
    {
        if (_fadedOut) return;
        _fadedOut = true;
        _peekOpenTimer.Stop();
        if (_pin is not null) _pin.HideAllowed = true;

        var animation = new DoubleAnimation(0, FadeDuration) { FillBehavior = FillBehavior.HoldEnd };
        animation.Completed += (_, _) =>
        {
            if (_fadedOut) Hide(); // Bu arada FadeIn çağrıldıysa gizleme.
        };
        BeginAnimation(OpacityProperty, animation);
    }

    /// <summary>Kutuyu solarak geri getirir.</summary>
    public void FadeIn()
    {
        if (!_fadedOut) return;
        _fadedOut = false;
        if (_pageHidden) return;
        if (_pin is not null) _pin.HideAllowed = false;

        Opacity = 1;
        var animation = new DoubleAnimation(0, 1, FadeDuration) { FillBehavior = FillBehavior.Stop };
        BeginAnimation(OpacityProperty, animation); // İlk karede görünmez başlasın, sonra göster.
        if (!IsVisible)
            Show();
    }

    // ================================================================ Peek (pencerelerin üstüne çıkma)

    /// <summary>
    /// Kutuyu geçici olarak tüm pencerelerin üstüne getirir (Quick-Hide ile gizliyse de gösterir).
    /// Görünürlük modları Peek boyunca devre dışıdır: kutu tam görünür.
    /// </summary>
    public void EnterPeek()
    {
        if (_pin is null) return;
        _pin.Raise();
        _concealTimer.Stop();
        Reveal(animate: false);

        if (_fadedOut)
        {
            FadeIn(); // 0 → 1 solarak görünür olur.
        }
        else
        {
            var animation = new DoubleAnimation(0, 1, FadeDuration) { FillBehavior = FillBehavior.Stop };
            Opacity = 1;
            BeginAnimation(OpacityProperty, animation);
        }
    }

    /// <summary>Peek bitti: masaüstü katmanına (en alta) döner; Quick-Hide hâlâ açıksa yeniden gizlenir.</summary>
    public void ExitPeek(bool hideAgain)
    {
        _pin?.Lower();
        if (hideAgain)
            FadeOut();
        else
            ScheduleConceal();
    }

    // ================================================================ Görünürlük modları

    /// <summary>Kutunun kendi modu, yoksa Ayarlar'daki varsayılan.</summary>
    public FenceVisibilityMode EffectiveVisibilityMode => Config.VisibilityMode ?? _manager.Settings.DefaultVisibilityMode;

    /// <summary>Mod veya ayar değişti: önce tam görünür hâle dön, fare dışarıdaysa yeni moda göre gizlen.</summary>
    public void ApplyVisibilityMode()
    {
        if (Handle == IntPtr.Zero) return;
        _concealTimer.Stop();
        if (_concealed)
        {
            // Önceki modun kalıntılarını temizle (ör. Bukalemun → Fareyle belirme).
            _concealed = false;
            RootBorder.BeginAnimation(OpacityProperty, null);
            RootBorder.Opacity = 1;
            TitleBar.BeginAnimation(OpacityProperty, null);
            TitleBar.Opacity = 1;
            TabStripBar.BeginAnimation(OpacityProperty, null);
            TabStripBar.Opacity = 1;
            ApplyBackdrop();
        }
        if (EffectiveVisibilityMode != FenceVisibilityMode.Normal && !IsCursorInsideWindow())
            Conceal(animate: false);
    }

    private void ScheduleConceal()
    {
        if (EffectiveVisibilityMode == FenceVisibilityMode.Normal || _concealed) return;
        _concealTimer.Stop();
        _concealTimer.Start(); // ~200 ms: kutunun kenarında gezinen fare titreşim yaratmasın.
    }

    private void ConcealTimer_Tick(object? sender, EventArgs e)
    {
        if (EffectiveVisibilityMode == FenceVisibilityMode.Normal || _concealed)
        {
            _concealTimer.Stop();
            return;
        }

        // Fare hâlâ üstündeyse, menü açıksa, ad düzenleniyorsa, sürükleme veya Peek sürüyorsa bekle.
        bool menuOpen = RootBorder.ContextMenu?.IsOpen == true || _itemMenuOpen;
        if (IsCursorInsideWindow() || menuOpen || _renaming || _renamingItem is not null || _dragSourceActive
            || _inSizeMove || _insertion is not null || _manager.IsPeekActive)
            return;

        _concealTimer.Stop();
        Conceal(animate: true);
    }

    /// <summary>Fare dışarıda: moda göre arka planı/başlığı kaybeder veya kutuyu soluklaştırır.</summary>
    private void Conceal(bool animate)
    {
        FenceVisibilityMode mode = EffectiveVisibilityMode;
        if (mode == FenceVisibilityMode.Normal || _concealed || _manager.IsPeekActive) return;
        _concealed = true;

        Duration d = animate ? ConcealDuration : new Duration(TimeSpan.Zero);
        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };

        if (mode == FenceVisibilityMode.HoverReveal)
        {
            Animate(TitleBar, OpacityProperty, 0, d, ease);
            Animate(TabStripBar, OpacityProperty, 0, d, ease);
            if (_tintBrush is not null) Animate(_tintBrush, Brush.OpacityProperty, 0, d, ease);
        }
        else
        {
            Animate(RootBorder, OpacityProperty, Math.Clamp(_manager.Settings.ChameleonOpacity, 0.1, 0.6), d, ease);
        }

        // Bulanıklık ve DWM çerçevesi animasyon bitince kalkar (ani bir "pat" görüntüsü olmasın).
        if (animate)
        {
            var t = new DispatcherTimer { Interval = ConcealDuration.TimeSpan };
            t.Tick += (_, _) =>
            {
                t.Stop();
                if (_concealed) ApplyBackdrop();
            };
            t.Start();
        }
        else
        {
            ApplyBackdrop();
        }
    }

    /// <summary>Fare girdi (veya Peek / sürükle-bırak): kutu ~150 ms'de tam görünür olur.</summary>
    private void Reveal(bool animate = true)
    {
        _concealTimer.Stop();
        if (!_concealed) return;
        _concealed = false;
        ApplyBackdrop(); // Bulanıklık ve çerçeve hemen geri gelsin, içerik üstüne belirsin.

        Duration d = animate ? RevealDuration : new Duration(TimeSpan.Zero);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        Animate(TitleBar, OpacityProperty, 1, d, ease);
        Animate(TabStripBar, OpacityProperty, 1, d, ease);
        Animate(RootBorder, OpacityProperty, 1, d, ease);
        if (_tintBrush is not null) Animate(_tintBrush, Brush.OpacityProperty, 1, d, ease);
    }

    /// <summary>Değeri yumuşakça değiştirir; animasyon bitince taban değer kalır (saat çalışmaya devam etmez).</summary>
    private static void Animate(IAnimatable target, DependencyProperty property, double to, Duration duration, IEasingFunction ease)
    {
        if (duration.TimeSpan <= TimeSpan.Zero)
        {
            target.BeginAnimation(property, null);
            ((DependencyObject)target).SetValue(property, to);
            return;
        }
        var animation = new DoubleAnimation(to, duration) { EasingFunction = ease, FillBehavior = FillBehavior.Stop };
        animation.Completed += (_, _) => ((DependencyObject)target).SetValue(property, to);
        target.BeginAnimation(property, animation, HandoffBehavior.SnapshotAndReplace);
        ((DependencyObject)target).SetValue(property, to);
    }

    // ================================================================ Bağlam menüsü

    private void BuildColorMenu()
    {
        foreach ((string name, string hex) in Palette)
        {
            var swatch = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            swatch.Freeze();
            var item = new MenuItem
            {
                Header = name,
                Tag = hex,
                IsCheckable = true,
                Icon = new Border
                {
                    Width = 14,
                    Height = 14,
                    CornerRadius = new CornerRadius(3),
                    Background = swatch,
                    BorderBrush = Brushes.Gray,
                    BorderThickness = new Thickness(1),
                },
            };
            item.Click += Color_Click;
            ColorMenu.Items.Add(item);
        }
    }

    /// <summary>Simgeye sağ tıklanınca (veya menü tuşu) kutu menüsü yerine simge menüsü açılır.</summary>
    private void RootBorder_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject d || FindAncestor<ListBoxItem>(d) is not ListBoxItem container)
            return; // Boş alan / başlık: kutu menüsü.

        e.Handled = true;
        if (FindAncestor<TextBox>(d) is not null) return; // Ad düzenleyicinin kendi menüsü.
        if (container.DataContext is DesktopItemViewModel vm)
            ShowItemMenu(container, vm);
    }

    // ================================================================ Simge menüsü

    private void ShowItemMenu(ListBoxItem container, DesktopItemViewModel vm)
    {
        if (!container.IsSelected)
        {
            // Klavyeyle (menü tuşu) seçili olmayan öğede açıldıysa yalnızca onu seç.
            ItemsList.SelectedItems.Clear();
            container.IsSelected = true;
        }

        List<DesktopItemViewModel> selected = SelectedInDisplayOrder();
        if (selected.Count == 0) selected.Add(vm);

        var context = new ItemCommandContext(
            selected.Select(i => i.FullPath).ToList(),
            this,
            IsPortal,
            Open: () => OpenItems(selected),
            BeginRename: () => BeginItemRename(selected[0]));

        var menu = new ContextMenu { PlacementTarget = container };
        foreach (IItemCommandProvider provider in _manager.ItemCommandProviders)
        {
            IEnumerable<ItemCommand> commands;
            try
            {
                commands = provider.GetCommands(context).ToList();
            }
            catch (Exception ex)
            {
                Logger.Error($"Menü sağlayıcısı hata verdi: {provider.GetType().Name}", ex);
                continue;
            }

            foreach (ItemCommand command in commands)
            {
                if (command.BeginsGroup && menu.Items.Count > 0)
                    menu.Items.Add(new Separator());

                var item = new MenuItem
                {
                    Header = command.Header,
                    InputGestureText = command.InputGesture ?? string.Empty,
                    IsEnabled = command.IsEnabled,
                    FontWeight = command.IsDefault ? FontWeights.SemiBold : FontWeights.Normal,
                };
                Action execute = command.Execute;
                // Menü kapandıktan sonra çalıştır: yeniden adlandırma odağı menüye kaptırmasın.
                item.Click += (_, _) => Dispatcher.InvokeAsync(() => RunCommand(command.Header, execute), DispatcherPriority.Input);
                menu.Items.Add(item);
            }
        }

        _itemMenuOpen = true;
        menu.Closed += (_, _) => _itemMenuOpen = false;
        menu.IsOpen = true;
    }

    private static void RunCommand(string name, Action execute)
    {
        try
        {
            execute();
        }
        catch (Exception ex)
        {
            Logger.Error($"Komut çalıştırılamadı: {name}", ex);
            MessageBox.Show($"\"{name}\" çalıştırılamadı.\n\n{ex.Message}", "DeskFence",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // ================================================================ Satır içi yeniden adlandırma

    /// <summary>
    /// Simgenin adını yerinde düzenlemeye başlar (Explorer gibi: uzantı gizliyse korunur, görünüyorsa
    /// yalnızca ad kısmı seçilir). Enter/odak kaybı: kaydet, Esc: vazgeç.
    /// </summary>
    public void BeginItemRename(DesktopItemViewModel vm)
    {
        if (_renaming || _renamingItem is not null) return;
        if (DesktopService.IsVirtualShellPath(vm.FullPath)) return;
        if (!File.Exists(vm.FullPath) && !Directory.Exists(vm.FullPath)) return;

        _renamingItem = vm;
        ItemsList.SelectedItems.Clear();
        ItemsList.SelectedItem = vm;
        ItemsList.ScrollIntoView(vm);
        vm.IsRenaming = true;

        // Masaüstü katmanındaki pencere klavye girdisi için etkinleşmeli (z-sırası yine en altta kalır).
        Activate();
        Dispatcher.InvokeAsync(() => FocusItemEditor(vm), DispatcherPriority.Loaded);
    }

    private void FocusItemEditor(DesktopItemViewModel vm)
    {
        if (!ReferenceEquals(_renamingItem, vm)) return;
        if (ItemsList.ItemContainerGenerator.ContainerFromItem(vm) is not ListBoxItem container
            || FindDescendant<TextBox>(container) is not TextBox editor)
        {
            EndItemRename(commit: false, refocus: false);
            return;
        }

        string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(vm.FullPath));
        string ext = vm.Item.IsFolder ? string.Empty : Path.GetExtension(name);
        string stem = Path.GetFileNameWithoutExtension(name);
        bool hideExtension = ext.Length > 0 && stem.Length > 0
            && (vm.Item.IsShortcut || string.Equals(vm.DisplayName, stem, StringComparison.Ordinal));

        _itemEditor = editor;
        _renameSuffix = hideExtension ? ext : string.Empty;
        editor.Text = hideExtension ? stem : name;

        int selectLength = !hideExtension && ext.Length > 0 && stem.Length > 0 ? stem.Length : editor.Text.Length;
        editor.Focus();
        Keyboard.Focus(editor);
        editor.Select(0, selectLength);
    }

    private void EndItemRename(bool commit, bool refocus)
    {
        if (_renamingItem is not DesktopItemViewModel vm) return;

        string text = (_itemEditor?.Text ?? string.Empty).Trim();
        string suffix = _renameSuffix;
        _renamingItem = null; // Önce temizle: düzenleyici gizlenirken gelen LostKeyboardFocus tekrar girmesin.
        _itemEditor = null;

        if (refocus && ItemsList.ItemContainerGenerator.ContainerFromItem(vm) is ListBoxItem container)
            container.Focus();
        vm.IsRenaming = false;

        // Explorer gibi: boş ad sessizce eski ada döner.
        if (!commit || text.Length == 0) return;
        if (!File.Exists(vm.FullPath) && !Directory.Exists(vm.FullPath)) return; // Bu arada silindi.
        _ = ShellFileActions.RenameAsync(vm.FullPath, text + suffix);
    }

    private void ItemEditor_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            EndItemRename(commit: true, refocus: true);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            EndItemRename(commit: false, refocus: true);
            e.Handled = true;
        }
    }

    private void ItemEditor_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) =>
        EndItemRename(commit: true, refocus: false);

    private static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) return match;
            if (FindDescendant<T>(child) is T nested) return nested;
        }
        return null;
    }

    // ================================================================ Klasör Portalı

    private void AttachPortal()
    {
        _portal = _manager.CreatePortalSource(ActiveBucket);
        _portal.Changed += Portal_Changed;
        _portal.Navigated += Portal_Navigated;
        _portal.Start();
    }

    private void DetachPortal()
    {
        if (_portal is null) return;
        _portal.Changed -= Portal_Changed;
        _portal.Navigated -= Portal_Navigated;
        _portal.Dispose();
        _portal = null;
    }

    /// <summary>Portalın kök klasörü değişti: kaynağı baştan kur.</summary>
    public void ResetPortal()
    {
        EndItemRename(commit: false, refocus: false);
        DetachPortal();
        Items.Clear();
        if (ActiveBucket.IsFolderPortal)
            AttachPortal();
        UpdateTitleChrome();
        UpdateEmptyHint();
    }

    private void Portal_Changed(object? sender, EventArgs e)
    {
        if (_portal is null) return;

        // Gezinmede odaktaki simge listeden kalkar; odak listede kalsın ki Backspace / Alt+Sol / oklar çalışsın.
        // WPF odağı kaldırılan öğeden gecikmeli olarak düşürür; bu yüzden düzene oturduktan sonra kontrol et.
        bool hadFocus = ItemsList.IsKeyboardFocusWithin;
        SetItems(_portal.Items);
        if (hadFocus)
        {
            Dispatcher.InvokeAsync(() =>
            {
                if (IsActive && Keyboard.FocusedElement is not ListBoxItem { IsVisible: true } && _renamingItem is null)
                    ItemsList.Focus();
            }, DispatcherPriority.Loaded);
        }
        UpdateEmptyHint();
        UpdateTitleChrome();
    }

    private void Portal_Navigated(object? sender, EventArgs e)
    {
        EndItemRename(commit: false, refocus: false);
        ItemsList.UnselectAll();
        _scroll ??= ItemsList.Template?.FindName("PART_Scroll", ItemsList) as ScrollViewer;
        _scroll?.ScrollToTop();
        UpdateTitleChrome();
    }

    private void Back_Click(object sender, RoutedEventArgs e) => _portal?.GoBack();

    /// <summary>Başlık metni, portal Geri düğmesi/klasör simgesi ve ipucu.</summary>
    public void RefreshTitle() => UpdateTitleChrome();

    private void UpdateTitleChrome()
    {
        bool portal = _portal is not null;
        bool canGoBack = _portal?.CanGoBack == true;

        BackButton.Visibility = canGoBack ? Visibility.Visible : Visibility.Collapsed;
        PortalGlyph.Visibility = portal && !canGoBack ? Visibility.Visible : Visibility.Collapsed;
        bool locked = _manager.Settings.LockFences;
        double leftMargin = portal ? 34 : 12;
        double rightMargin = 56 + (locked ? 16 : 0) + (PrivacyGlyph.Visibility == Visibility.Visible ? 16 : 0);
        double side = Config.TitleAlignment == TitleAlignmentMode.Center ? Math.Max(leftMargin, rightMargin) : leftMargin;
        TitleText.Margin = Config.TitleAlignment == TitleAlignmentMode.Center
            ? new Thickness(side, 0, side, 0)
            : new Thickness(leftMargin, 0, rightMargin, 0);

        if (!_renaming)
        {
            string text = ActiveBucket.Title;
            if (canGoBack)
            {
                string[] parts = _portal!.RelativePath.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
                text += parts.Length > 1 ? $"  ›  …  ›  {parts[^1]}" : $"  ›  {parts[^1]}";
            }
            TitleText.Text = text;
        }

        TitleBar.ToolTip = portal
            ? _portal!.CurrentPath + (_portal.IsTruncated ? $"\nİlk {FolderPortalSource.MaxItems} öğe gösteriliyor." : string.Empty)
            : null;
    }

    private void UpdateEmptyHint()
    {
        if (!string.IsNullOrWhiteSpace(_searchQuery))
        {
            EmptyHint.Text = "Eşleşen öğe bulunamadı";
            return;
        }
        EmptyHint.Text = _portal is null
            ? "Öğeleri buraya sürükleyin"
            : _portal.Status switch
            {
                PortalStatus.Loading => "Yükleniyor…",
                PortalStatus.Missing => $"Klasör bulunamadı:\n{_portal.CurrentPath}",
                PortalStatus.AccessDenied => "Bu klasöre erişim izni yok.",
                _ => "Bu klasör boş",
            };
    }

    /// <summary>Kutunun altında birkaç saniyelik kısa bilgi gösterir.</summary>
    public void ShowToast(string message)
    {
        ToastText.Text = message;
        Toast.Visibility = Visibility.Visible;
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    private void ContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        bool systemBlur = WindowEffects.IsSystemTransparencyEnabled();

        // Windows saydamlık efektleri kapalıyken akrilik/blur uygulanamaz: menü gerçekte olanı göstersin.
        BackdropMode mode = systemBlur ? _manager.Settings.Backdrop : BackdropMode.Transparent;
        AcrylicItem.IsChecked = mode == BackdropMode.Acrylic;
        BlurItem.IsChecked = mode == BackdropMode.Blur;
        TransparentItem.IsChecked = mode == BackdropMode.Transparent;
        AcrylicItem.IsEnabled = BlurItem.IsEnabled = systemBlur;
        TransparencyNote.Visibility = systemBlur ? Visibility.Collapsed : Visibility.Visible;
        ReduceBlurItem.IsChecked = _manager.Settings.ReduceBlurWhileDragging;

        foreach (MenuItem item in ColorMenu.Items.OfType<MenuItem>())
            item.IsChecked = string.Equals(item.Tag as string, Config.BackgroundColor, StringComparison.OrdinalIgnoreCase);

        foreach (MenuItem item in FontSizeMenu.Items.OfType<MenuItem>())
            item.IsChecked = ParseTag(item.Tag) is double size && Math.Abs(size - Config.FontSize) < 0.1;

        RollUpItem.IsChecked = Config.IsRolledUp;
        ExcludeQuickHideItem.IsChecked = Config.ExcludeFromQuickHide;
        string currentVis = Config.VisibilityMode?.ToString() ?? string.Empty;
        VisDefaultItem.Header = $"Varsayılan ({VisibilityModeName(_manager.Settings.DefaultVisibilityMode)})";
        foreach (MenuItem item in VisibilityMenu.Items.OfType<MenuItem>())
            item.IsChecked = (item.Tag as string ?? string.Empty) == currentVis;
        PeekMenuItem.InputGestureText = _manager.PeekHotKeyText;
        LockItem.IsChecked = _manager.Settings.LockFences;
        SnapItem.IsChecked = _manager.Settings.SnapEnabled;
        QuickHideItem.IsChecked = _manager.Settings.QuickHideEnabled;
        HideIconsItem.IsChecked = _manager.Settings.HideDesktopIcons;
        RestoreIconsItem.IsChecked = _manager.Settings.RestoreDesktopIconsOnExit;

        bool portal = ActiveBucket.IsFolderPortal;
        Visibility normalOnly = portal ? Visibility.Collapsed : Visibility.Visible;
        Visibility portalOnly = portal ? Visibility.Visible : Visibility.Collapsed;
        RulesItem.Visibility = ApplyRulesItem.Visibility = DefaultItem.Visibility = normalOnly;
        PortalOpenItem.Visibility = PortalRefreshItem.Visibility = PortalChangeItem.Visibility = portalOnly;
        RulesItem.Header = ActiveBucket.Rules.Count > 0 ? $"Sıralama Kuralları… ({ActiveBucket.Rules.Count})" : "Sıralama Kuralları…";
        RenameItem.Header = Config.IsTabbed ? "Sekmeyi Yeniden Adlandır" : "Yeniden Adlandır";
        DeleteItem.Header = Config.IsTabbed
            ? "Tüm Kutuyu Sil"
            : portal ? "Portalı Kaldır (klasöre dokunulmaz)" : "Kutuyu Sil";

        PopulateMoveToPageMenu();
        SyncExtendedContextMenu();

        // Portalda sıralama kalıcı bir ayardır (işaretli gösterilir); normal kutuda tek seferlik bir işlemdir.
        foreach (MenuItem item in SortMenu.Items.OfType<MenuItem>())
        {
            item.IsCheckable = portal;
            item.IsChecked = portal && item.Tag is string tag && tag == ActiveBucket.PortalSort.ToString();
        }

        bool isDefault = _manager.IsDefault(ActiveBucket);
        DefaultItem.IsChecked = isDefault;
        DefaultItem.IsEnabled = !isDefault;
        DeleteItem.IsEnabled = _manager.CanDelete(Config);

        _syncingMenu = true;
        OpacitySlider.Value = Math.Clamp(Config.Opacity, OpacitySlider.Minimum, OpacitySlider.Maximum);
        OpacityText.Text = FormatPercent(OpacitySlider.Value);
        _syncingMenu = false;
    }

    private void NewFence_Click(object sender, RoutedEventArgs e) => _manager.CreateFence(near: this);

    private void NewPortal_Click(object sender, RoutedEventArgs e) =>
        Dispatcher.InvokeAsync(() => _manager.CreateFolderPortal(this), DispatcherPriority.Input);

    private void Rules_Click(object sender, RoutedEventArgs e) =>
        Dispatcher.InvokeAsync(EditRules, DispatcherPriority.Input); // Menü kapandıktan sonra.

    private void EditRules()
    {
        IFenceBucket bucket = ActiveBucket;
        RulesWindow? dialog = DialogHost.Run(this, host =>
        {
            var window = new RulesWindow(bucket.Title, bucket.Rules) { Owner = host };
            return window.ShowDialog() == true ? window : null;
        });
        if (dialog is null) return;

        _manager.SetRules(bucket, dialog.Rules);
        if (dialog.ApplyNow)
            ApplyRulesAndReport();
        else
            ShowToast(dialog.Rules.Count == 0 ? "Kurallar temizlendi" : $"{dialog.Rules.Count} kural kaydedildi");
    }

    private void ApplyRules_Click(object sender, RoutedEventArgs e) => ApplyRulesAndReport();

    private void ApplyRulesAndReport()
    {
        int moved = _manager.ApplyRulesNow();
        ShowToast(moved switch
        {
            0 when !_manager.HasAnyRules => "Henüz hiçbir kutuda kural yok",
            0 => "Taşınacak öğe yok: hepsi kurallara uygun",
            1 => "1 öğe kurala göre taşındı",
            _ => $"{moved} öğe kurallara göre taşındı",
        });
    }

    private void PortalOpen_Click(object sender, RoutedEventArgs e)
    {
        if (_portal is not null)
            ShellLauncher.Open(new[] { _portal.CurrentPath });
    }

    private void PortalRefresh_Click(object sender, RoutedEventArgs e) => _portal?.Refresh();

    private void PortalChange_Click(object sender, RoutedEventArgs e) =>
        Dispatcher.InvokeAsync(() => _manager.ChangePortalFolder(this), DispatcherPriority.Input);

    private void Rename_Click(object sender, RoutedEventArgs e) =>
        Dispatcher.InvokeAsync(BeginRename, DispatcherPriority.Input); // Menü kapandıktan sonra odaklan.

    private void Color_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string hex }) return;
        Config.BackgroundColor = hex;
        ApplyBackdrop();
        _manager.RequestSave();
    }

    private void OpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        // InitializeComponent sırasında da tetiklenir; o anda Config henüz atanmamıştır.
        if (_syncingMenu || Config is null) return;

        Config.Opacity = Math.Round(e.NewValue, 2);
        OpacityText.Text = FormatPercent(e.NewValue);
        ApplyBackdrop(); // Canlı önizleme (akrilik tonu + WPF katmanı).
        _manager.RequestSave();
    }

    private void FontSize_Click(object sender, RoutedEventArgs e)
    {
        if (ParseTag((sender as MenuItem)?.Tag) is not double size) return;
        Config.FontSize = size;
        ApplyFontSize();
        _manager.RequestSave();
    }

    private void Sort_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag } || !Enum.TryParse(tag, out SortMode mode)) return;

        if (_portal is not null)
        {
            ActiveBucket.PortalSort = mode;
            _portal.Sort = mode;
            _manager.RequestSave();
        }
        else
        {
            _manager.SortFence(ActiveBucket, mode);
        }
    }

    private void Backdrop_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string tag } && Enum.TryParse(tag, out BackdropMode mode))
            _manager.SetBackdrop(mode);
    }

    private void ReduceBlur_Click(object sender, RoutedEventArgs e)
    {
        _manager.Settings.ReduceBlurWhileDragging = ReduceBlurItem.IsChecked;
        _manager.RequestSave();
    }

    private void Default_Click(object sender, RoutedEventArgs e) => _manager.SetDefaultFence(ActiveBucket);

    private void RollUp_Click(object sender, RoutedEventArgs e) => ToggleRollUp();

    private void QuickHide_Click(object sender, RoutedEventArgs e) => _manager.SetQuickHideEnabled(QuickHideItem.IsChecked);

    private void HideIcons_Click(object sender, RoutedEventArgs e) => _manager.SetHideDesktopIcons(HideIconsItem.IsChecked);

    private void RestoreIcons_Click(object sender, RoutedEventArgs e) => _manager.SetRestoreDesktopIconsOnExit(RestoreIconsItem.IsChecked);

    private void Delete_Click(object sender, RoutedEventArgs e) => _manager.DeleteFence(this);

    private void Lock_Click(object sender, RoutedEventArgs e) => _manager.SetLockFences(LockItem.IsChecked);

    private void Snap_Click(object sender, RoutedEventArgs e) => _manager.SetSnap(SnapItem.IsChecked);

    private void Settings_Click(object sender, RoutedEventArgs e) =>
        Dispatcher.InvokeAsync(_manager.OpenSettings, DispatcherPriority.Input);

    private void Exit_Click(object sender, RoutedEventArgs e) => _manager.Exit();

    private void ExcludeQuickHide_Click(object sender, RoutedEventArgs e) =>
        _manager.SetExcludeFromQuickHide(this, ExcludeQuickHideItem.IsChecked);

    private void Visibility_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag }) return;
        FenceVisibilityMode? mode = Enum.TryParse(tag, out FenceVisibilityMode m) ? m : null;
        _manager.SetFenceVisibilityMode(Config, mode);
    }

    private void Peek_Click(object sender, RoutedEventArgs e) =>
        Dispatcher.InvokeAsync(_manager.BeginPeek, DispatcherPriority.Input);

    internal static string VisibilityModeName(FenceVisibilityMode mode) => mode switch
    {
        FenceVisibilityMode.HoverReveal => "Fareyle belirme",
        FenceVisibilityMode.Chameleon => "Bukalemun",
        _ => "Normal",
    };

    /// <summary>Sürükleyerek çizilen kutu: konum/boyutu fiziksel piksellerle uygular ve kaydeder.</summary>
    public void SetPhysicalBounds(int left, int top, int width, int height)
    {
        if (Handle == IntPtr.Zero) return;
        NativeMethods.SetWindowPos(Handle, IntPtr.Zero, left, top, width, height,
            NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOOWNERZORDER);
        UpdateLayout();
        Config.Left = Left;
        Config.Top = Top;
        Config.Width = ActualWidth;
        Config.Height = ActualHeight;
    }

    private static double? ParseTag(object? tag) =>
        tag is string s && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : null;

    private static string FormatPercent(double value) => $"%{Math.Round(value * 100):0}";
}

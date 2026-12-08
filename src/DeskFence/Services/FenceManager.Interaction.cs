using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using DeskFence.Models;
using DeskFence.Native;
using DeskFence.Views;

namespace DeskFence.Services;

/// <summary>
/// Faz 7: masaüstü davranışları — Quick-Hide hariç tutma, Peek, görünürlük modları, sürükleyerek kutu çizme.
/// </summary>
public sealed partial class FenceManager
{
    private GlobalHotKey? _hotKey;
    private bool _peekActive;
    private DateTime _peekEndedUtc;
    private readonly DispatcherTimer _traySelectTimer = new();

    // Sürükleyerek çizme ve masaüstü seçim karesi (marquee)
    private SelectionOverlay? _overlay;
    private bool _drawing;
    private bool _drawCancelled;
    private int _drawX0, _drawY0;
    private bool _marqueeActive;
    private int _marqueeX0, _marqueeY0;

    private void InitInteraction()
    {
        _mouse.QuickHideTriggered += (_, _) => ToggleQuickHide();
        _mouse.ButtonDown += OnGlobalButtonDown;
        _mouse.DragStarted += OnDrawStarted;
        _mouse.DragMoved += OnDrawMoved;
        _mouse.DragEnded += OnDrawEnded;
        _mouse.PageSwitchRequested += SwitchPageRelative;
        _mouse.MarqueeStarted += OnMarqueeStarted;
        _mouse.MarqueeMoved += OnMarqueeMoved;
        _mouse.MarqueeEnded += OnMarqueeEnded;

        // Tepsi: tek tık Peek'tir ama çift tıkın ilk tıkı da tek tık olarak gelir; çift tık süresi kadar bekle.
        _traySelectTimer.Interval = TimeSpan.FromMilliseconds(NativeMethods.GetDoubleClickTime());
        _traySelectTimer.Tick += (_, _) =>
        {
            _traySelectTimer.Stop();
            TogglePeekFromTray();
        };

        Application.Current.Deactivated += (_, _) =>
        {
            // Kutular dışında başka bir pencereye geçildi (tıklama veya Alt+Tab).
            if (_peekActive)
                Application.Current.Dispatcher.InvokeAsync(() =>
                {
                    if (_peekActive && !Application.Current.Windows.OfType<Window>().Any(w => w.IsActive))
                        EndPeek("başka pencere");
                }, DispatcherPriority.Background);
        };
    }

    private void StartInteraction()
    {
        ConfigureMouse();
        try
        {
            _hotKey = new GlobalHotKey();
            _hotKey.Pressed += (_, _) => TogglePeek();
            RegisterPeekHotKey();
        }
        catch (Exception ex)
        {
            Logger.Error("Peek kısayolu penceresi oluşturulamadı.", ex);
        }
    }

    private void DisposeInteraction()
    {
        _traySelectTimer.Stop();
        _mouse.Dispose();
        _hotKey?.Dispose();
        _hotKey = null;
        _overlay?.Close();
        _overlay = null;
    }

    /// <summary>Fare kancasını yalnızca gereken özellikler açıkken kurulu tutar.</summary>
    private void ConfigureMouse() =>
        _mouse.Configure(Settings.QuickHideEnabled, Settings.DragCreateTrigger, _peekActive,
            Settings.PageSwitchEnabled && PageCount > 1, Settings.HideDesktopIcons);

    // ================================================================== Quick-Hide: hariç tutma

    public void SetExcludeFromQuickHide(FenceWindow window, bool exclude)
    {
        window.Config.ExcludeFromQuickHide = exclude;
        if (_quickHidden && !_peekActive && window.Config.PageIndex == CurrentPageIndex)
        {
            if (exclude) window.FadeIn();
            else window.FadeOut();
        }
        Logger.Info($"'{window.Config.Title}' Quick-Hide'dan {(exclude ? "hariç tutuldu" : "yeniden dahil edildi")}.");
        RequestSave();
    }

    // ================================================================== Peek

    /// <summary>Kutular şu anda pencerelerin üstünde mi?</summary>
    public bool IsPeekActive => _peekActive;

    /// <summary>Peek kısayolunun kullanıcıya gösterilen metni (kayıtlı değilse boş).</summary>
    public string PeekHotKeyText => _hotKey?.Current?.ToDisplayString() ?? string.Empty;

    /// <summary>Ayarlardaki kısayol kayıtlı mı (başka bir uygulama kullanıyor olabilir)?</summary>
    public bool IsPeekHotKeyRegistered => _hotKey?.Current is not null;

    public void TogglePeek()
    {
        if (_peekActive) EndPeek("kısayol");
        else BeginPeek();
    }

    public void BeginPeek()
    {
        List<FenceWindow> activePageWindows = _windows.Values.Where(w => w.Config.PageIndex == CurrentPageIndex).ToList();
        if (_shuttingDown || _peekActive || activePageWindows.Count == 0) return;
        _peekActive = true;

        foreach (FenceWindow w in activePageWindows)
            w.EnterPeek();

        // Esc'nin çalışması ve "başka pencereye geçince kapanma" için bir kutu etkin olmalı.
        // Kısayol (WM_HOTKEY) ve tepsi tıklaması bize ön plana geçme hakkı verir.
        FenceWindow target = activePageWindows.FirstOrDefault(IsCursorOver) ?? activePageWindows[0];
        target.Activate();

        ConfigureMouse(); // Kutular dışına tıklamayı yakalamak için.
        Logger.Info("Peek açıldı.");
    }

    /// <summary>Peek'i kapatır; kutular masaüstü katmanına döner. Açık değilse bir şey yapmaz.</summary>
    public void EndPeek(string reason)
    {
        if (!_peekActive) return;
        _peekActive = false;
        _peekEndedUtc = DateTime.UtcNow;

        foreach (FenceWindow w in _windows.Values)
        {
            if (w.Config.PageIndex == CurrentPageIndex)
                w.ExitPeek(hideAgain: _quickHidden && !w.Config.ExcludeFromQuickHide);
        }

        ConfigureMouse();
        Logger.Info($"Peek kapandı ({reason}).");
    }

    private static bool IsCursorOver(FenceWindow w)
    {
        if (w.Handle == IntPtr.Zero || !NativeMethods.GetCursorPos(out NativeMethods.POINT p)) return false;
        return NativeMethods.GetWindowRect(w.Handle, out NativeMethods.RECT r)
               && p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom;
    }

    /// <summary>Peek açıkken fareye basıldı: kendi pencerelerimizin (kutular, menüler, ayarlar) dışındaysa kapat.</summary>
    private void OnGlobalButtonDown(int x, int y)
    {
        if (!_peekActive) return;
        IntPtr hwnd = NativeMethods.WindowFromPoint(new NativeMethods.POINT { X = x, Y = y });
        IntPtr root = hwnd == IntPtr.Zero ? IntPtr.Zero : NativeMethods.GetAncestor(hwnd, NativeMethods.GA_ROOT);
        if (root != IntPtr.Zero)
        {
            NativeMethods.GetWindowThreadProcessId(root, out uint pid);
            if (pid == (uint)Environment.ProcessId) return;
        }
        EndPeek("dışarı tıklandı");
    }

    private void OnTraySelect(bool keyboard)
    {
        if (keyboard)
        {
            TogglePeekFromTray();
            return;
        }
        _traySelectTimer.Stop();
        _traySelectTimer.Start();
    }

    private void OnTrayDoubleClick()
    {
        _traySelectTimer.Stop(); // Çift tık: Peek değil, Quick-Hide.
        ToggleQuickHide();
    }

    private void TogglePeekFromTray()
    {
        // Peek açıkken tepsiye tıklamak önce "dışarı tıklama" ile Peek'i kapatır; hemen yeniden açmayalım.
        if (!_peekActive && (DateTime.UtcNow - _peekEndedUtc).TotalMilliseconds < 600) return;
        TogglePeek();
    }

    /// <summary>Kısayolu değiştirir ("" = kısayol yok). Kayıt başarısızsa false; ayar yine de saklanır.</summary>
    public bool SetPeekHotKey(string gesture)
    {
        Settings.PeekHotKey = gesture;
        RequestSave();
        return RegisterPeekHotKey();
    }

    /// <summary>Ayarlarda yeni kısayol yakalanırken eski kısayol tuşları yutmasın diye geçici olarak bırakılır.</summary>
    public void SuspendPeekHotKey(bool suspend)
    {
        if (suspend)
            _hotKey?.Register(null);
        else
            RegisterPeekHotKey();
    }

    private bool RegisterPeekHotKey()
    {
        if (_hotKey is null) return false;
        if (!HotKeyGesture.TryParse(Settings.PeekHotKey, out HotKeyGesture g))
        {
            _hotKey.Register(null);
            return string.IsNullOrWhiteSpace(Settings.PeekHotKey);
        }
        bool ok = _hotKey.Register(g);
        if (ok)
            Logger.Info($"Peek kısayolu: {g.ToDisplayString()}");
        else
            Logger.Error($"Peek kısayolu kaydedilemedi (başka bir uygulama kullanıyor olabilir): {g.ToDisplayString()}");
        return ok;
    }

    // ================================================================== Görünürlük modları

    public void SetFenceVisibilityMode(FenceConfig fence, FenceVisibilityMode? mode)
    {
        fence.VisibilityMode = mode;
        if (_windows.TryGetValue(fence.Id, out FenceWindow? w))
            w.ApplyVisibilityMode();
        RequestSave();
    }

    public void SetDefaultVisibilityMode(FenceVisibilityMode mode)
    {
        Settings.DefaultVisibilityMode = mode;
        foreach (FenceWindow w in _windows.Values)
            w.ApplyVisibilityMode();
        RequestSave();
    }

    public void SetChameleonOpacity(double opacity)
    {
        Settings.ChameleonOpacity = Math.Clamp(opacity, 0.1, 0.6);
        foreach (FenceWindow w in _windows.Values)
            w.ApplyVisibilityMode();
        RequestSave();
    }

    // ================================================================== Sürükleyerek kutu çizme

    public void SetDragCreateTrigger(DragCreateTrigger trigger)
    {
        Settings.DragCreateTrigger = trigger;
        ConfigureMouse();
        RequestSave();
    }

    private void OnDrawStarted(int x, int y)
    {
        if (_shuttingDown) return;
        _marqueeActive = false;
        _drawing = true;
        _drawCancelled = false;
        _drawX0 = x;
        _drawY0 = y;
        _overlay ??= new SelectionOverlay();
        UpdateOverlay(x, y);
    }

    private void OnDrawMoved(int x, int y)
    {
        if (!_drawing || _drawCancelled) return;
        if (InputNativeMethods.IsKeyDown(InputNativeMethods.VK_ESCAPE))
        {
            _drawCancelled = true;
            _overlay?.HideOverlay();
            return;
        }
        UpdateOverlay(x, y);
    }

    private void OnDrawEnded(int x, int y)
    {
        if (!_drawing) return;
        _drawing = false;
        if (_drawCancelled || _overlay is null)
        {
            _overlay?.HideOverlay();
            return;
        }

        NativeMethods.RECT r = Normalize(_drawX0, _drawY0, x, y);
        if (!IsLargeEnough(r))
        {
            _overlay.HideOverlay();
            return;
        }

        _overlay.ShowRect(r, valid: true, label: SizeLabel(r));
        ShowDrawMenu(r);
    }

    private void UpdateOverlay(int x, int y)
    {
        NativeMethods.RECT r = Normalize(_drawX0, _drawY0, x, y);
        _overlay?.ShowRect(r, IsLargeEnough(r), SizeLabel(r));
    }

    private static NativeMethods.RECT Normalize(int x0, int y0, int x1, int y1) => new()
    {
        Left = Math.Min(x0, x1),
        Top = Math.Min(y0, y1),
        Right = Math.Max(x0, x1),
        Bottom = Math.Max(y0, y1),
    };

    /// <summary>En az 50×50 (ölçeklenmiş: %150'de 75×75 piksel).</summary>
    private static bool IsLargeEnough(NativeMethods.RECT r)
    {
        double scale = DisplayLayout.ScaleAt(r);
        return r.Right - r.Left >= 50 * scale && r.Bottom - r.Top >= 50 * scale;
    }

    private static string SizeLabel(NativeMethods.RECT r)
    {
        double scale = DisplayLayout.ScaleAt(r);
        return $"{Math.Round((r.Right - r.Left) / scale)} × {Math.Round((r.Bottom - r.Top) / scale)}";
    }

    private void ShowDrawMenu(NativeMethods.RECT r)
    {
        if (_overlay is null) return;

        var menu = new ContextMenu
        {
            PlacementTarget = _overlay,
            Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint,
        };
        Action? chosen = null;
        MenuItem Item(string header, Action? action, bool isDefault = false)
        {
            var mi = new MenuItem { Header = header, FontWeight = isDefault ? FontWeights.SemiBold : FontWeights.Normal };
            mi.Click += (_, _) => chosen = action;
            return mi;
        }
        menu.Items.Add(Item("Buraya Yeni Fence Oluştur", () => CreateFenceAt(r), isDefault: true));
        menu.Items.Add(Item("Buraya Klasör Portalı Oluştur…", () => CreateFolderPortal(null, r)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("İptal", null));

        menu.Closed += (_, _) =>
        {
            _overlay?.HideOverlay();
            if (chosen is { } action)
            {
                // Menü tamamen kapandıktan sonra (klasör seçme penceresi, yeniden adlandırma odağı).
                Application.Current.Dispatcher.InvokeAsync(() =>
                {
                    try
                    {
                        action();
                    }
                    catch (Exception ex)
                    {
                        Logger.Error("Çizilen alana kutu oluşturulamadı.", ex);
                    }
                }, DispatcherPriority.Input);
            }
        };

        // Menü dışına tıklayınca kapanması ve klavyeyle seçilebilmesi için menünün sahibi ön planda olmalı.
        _overlay.PrepareForMenu();
        menu.IsOpen = true;
    }

    /// <summary>Çizilen dikdörtgende (fiziksel piksel) yeni kutu açar ve başlığını düzenlemeye alır.</summary>
    internal void CreateFenceAt(NativeMethods.RECT r)
    {
        if (_quickHidden)
            ToggleQuickHide();

        double scale = DisplayLayout.ScaleAt(r);
        var fence = new FenceConfig
        {
            Title = "Yeni Kutu",
            PageIndex = CurrentPageIndex,
            Left = r.Left / scale,
            Top = r.Top / scale,
            Width = (r.Right - r.Left) / scale,
            Height = (r.Bottom - r.Top) / scale,
        };
        _layout.Fences.Add(fence);
        FenceWindow window = Open(fence);
        window.SetPhysicalBounds(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
        RequestSave();
        Logger.Info($"Çizilen alana kutu oluşturuldu: ({r.Left},{r.Top}) {r.Right - r.Left}×{r.Bottom - r.Top} px");
        window.BeginRenameWhenReady();
    }

    // ================================================================== Masaüstü sol tık seçim karesi (simgeler gizliyken)

    private void OnMarqueeStarted(int x, int y)
    {
        if (_shuttingDown || _drawing) return;
        _marqueeActive = true;
        _marqueeX0 = x;
        _marqueeY0 = y;
        _overlay ??= new SelectionOverlay();
        _overlay.ShowMarquee(Normalize(x, y, x, y));
    }

    private void OnMarqueeMoved(int x, int y)
    {
        if (!_marqueeActive || _drawing) return;
        if (InputNativeMethods.IsKeyDown(InputNativeMethods.VK_ESCAPE))
        {
            OnMarqueeEnded();
            return;
        }
        _overlay?.ShowMarquee(Normalize(_marqueeX0, _marqueeY0, x, y));
    }

    private void OnMarqueeEnded()
    {
        if (!_marqueeActive) return;
        _marqueeActive = false;
        if (!_drawing)
            _overlay?.HideOverlay();
    }
}

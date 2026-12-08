using System.Runtime.InteropServices;
using DeskFence.Models;
using static DeskFence.Native.InputNativeMethods;
using static DeskFence.Native.NativeMethods;

namespace DeskFence.Native;

/// <summary>
/// Sistem genelinde tek WH_MOUSE_LL kancası (Explorer'a enjeksiyon yok). Üç iş yapar:
/// <list type="number">
/// <item>Sol çift tık algılama (Quick-Hide): Windows'un çift tık süresi ve SM_CX/CYDOUBLECLK alanı.</item>
/// <item>Boş masaüstünde sürükleyerek kutu çizme (sağ tuş veya Alt+sol tuş).</item>
/// <item>Peek açıkken herhangi bir tuşa basılmasını bildirme (kutu dışına tıklayınca kapatmak için).</item>
/// </list>
/// <para>
/// Performans: Düşük seviyeli kancalar TÜM fare olayları için, kancayı kuran iş parçacığında çağrılır.
/// Bu yüzden kanca kendi mesaj döngüsü olan ayrı bir iş parçacığında kurulur ve geri çağırmada yalnızca
/// birkaç tamsayı karşılaştırması ile hızlı Win32 sorguları (WindowFromPoint, sınıf adı) yapılır.
/// UI Otomasyonu gibi yavaş işler iş parçacığı havuzuna aktarılır.
/// </para>
/// <para>
/// Sağ tık güvenliği: Masaüstüne sağ tuşla basıldığında olay Explorer'a hemen iletilmez (yutulur), çünkü
/// bu noktada kullanıcının sürükleyip sürüklemeyeceği henüz bilinmez. Tuş sürüklenmeden bırakılırsa aynı
/// tık SendInput ile yeniden üretilir; Explorer normal masaüstü menüsünü açar. Basılan yer bir simgeyse ve
/// sürükleme başlarsa, tuşa basma olayı simgenin üstünde yeniden üretilir; simgeyi sağ tuşla sürükleme de
/// bozulmaz. Uygulamamızın UI iş parçacığı kilitlense bile bu mantık kanca iş parçacığında çalıştığından
/// Windows menüsü engellenmez.
/// </para>
/// </summary>
internal sealed class DesktopMouseHook : IDisposable
{
    /// <summary>Kendi ürettiğimiz (yeniden oynattığımız) olayları tanımak için dwExtraInfo işareti.</summary>
    private static readonly IntPtr InjectMarker = new(0x4446_4E43); // "DFNC"

    private const uint WM_APP_REPLAY_CLICK = 0x8000 + 21;
    private const uint WM_APP_REPLAY_DOWN = 0x8000 + 22;

    private enum DragState { Idle, Pending, Dragging, Passthrough }

    private readonly LowLevelMouseProc _proc; // GC toplamasın diye alan olarak tutulur.
    private readonly LowLevelKeyboardProc _kbProc;
    private readonly Func<int, int, bool> _isEmptyDesktop;
    private readonly uint _doubleClickTime;
    private readonly int _halfWidth;
    private readonly int _halfHeight;
    private readonly int _dragX;
    private readonly int _dragY;

    private Thread? _thread;
    private uint _threadId;
    private IntPtr _hook;
    private IntPtr _kbHook;

    // --- Yalnızca kanca iş parçacığından erişilir -----------------------------------
    private uint _lastDownTime;
    private POINT _lastDownPoint;

    private DragState _state;
    private bool _rightButton;
    private POINT _downPoint;
    private int _gesture;          // Her basışta artar; geç gelen sınıflandırma sonuçlarını ayıklar.
    private int _classification;   // 0 = bilinmiyor, 1 = boş masaüstü, 2 = simge/başka (iş parçacıkları arası)

    // Masaüstü simgeleri gizliyken sol tık alışkanlık seçim karesi (marquee)
    private bool _marqueePending;
    private bool _marqueeActive;
    private POINT _marqueeDownPoint;

    /// <param name="isEmptyDesktop">Nokta boş masaüstü mü (yavaş olabilir; iş parçacığı havuzunda çağrılır).</param>
    public DesktopMouseHook(Func<int, int, bool> isEmptyDesktop)
    {
        _proc = HookProc;
        _kbProc = KeyboardHookProc;
        _isEmptyDesktop = isEmptyDesktop;
        _doubleClickTime = GetDoubleClickTime();
        _halfWidth = Math.Max(1, NativeMethods.GetSystemMetrics(SM_CXDOUBLECLK) / 2);
        _halfHeight = Math.Max(1, NativeMethods.GetSystemMetrics(SM_CYDOUBLECLK) / 2);
        _dragX = Math.Max(2, InputNativeMethods.GetSystemMetrics(SM_CXDRAG));
        _dragY = Math.Max(2, InputNativeMethods.GetSystemMetrics(SM_CYDRAG));
    }

    // --- Ayarlar (UI iş parçacığından değişir, kanca iş parçacığında okunur) ----------
    private volatile bool _doubleClickEnabled;
    private volatile int _dragTrigger;
    private volatile bool _reportButtonDowns;
    private volatile bool _pageSwitchEnabled;
    private volatile bool _marqueeEnabled;

    public bool DoubleClickEnabled { get => _doubleClickEnabled; set => _doubleClickEnabled = value; }

    public DragCreateTrigger DragTrigger { get => (DragCreateTrigger)_dragTrigger; set => _dragTrigger = (int)value; }

    /// <summary>true iken her fiziksel tuşa basış <see cref="ButtonDown"/> ile bildirilir (Peek).</summary>
    public bool ReportButtonDowns { get => _reportButtonDowns; set => _reportButtonDowns = value; }

    /// <summary>true iken boş masaüstünde Alt+Tekerlek ve masaüstü odaktayken Alt+Sol/Sağ sayfa değiştirir.</summary>
    public bool PageSwitchEnabled { get => _pageSwitchEnabled; set => _pageSwitchEnabled = value; }

    /// <summary>true iken (Windows simgeleri gizliyken) boş masaüstünde sol tık sürükleyerek seçim karesi çizilir.</summary>
    public bool MarqueeEnabled { get => _marqueeEnabled; set => _marqueeEnabled = value; }

    // --- Olaylar: KANCA İŞ PARÇACIĞINDA tetiklenir; dinleyici bloklamamalı -----------

    /// <summary>Sol çift tık (fiziksel ekran koordinatları).</summary>
    public event Action<int, int>? DoubleClick;

    /// <summary>Herhangi bir fare tuşuna basıldı (yalnızca <see cref="ReportButtonDowns"/> açıkken).</summary>
    public event Action<int, int>? ButtonDown;

    /// <summary>Boş masaüstünde çizim başladı: başlangıç noktası.</summary>
    public event Action<int, int>? DragStarted;

    /// <summary>Çizim sürüyor: imlecin yeni konumu.</summary>
    public event Action<int, int>? DragMoved;

    /// <summary>Tuş bırakıldı: bitiş noktası.</summary>
    public event Action<int, int>? DragEnded;

    /// <summary>Masaüstü sayfası geçiş isteği: -1 önceki sayfa, +1 sonraki sayfa.</summary>
    public event Action<int>? PageSwitch;

    /// <summary>Boş masaüstünde sol tık seçim karesi (marquee) başladı / hareket etti / bitti.</summary>
    public event Action<int, int>? MarqueeStarted;
    public event Action<int, int>? MarqueeMoved;
    public event Action? MarqueeEnded;

    public bool IsInstalled => _hook != IntPtr.Zero;

    public void Start()
    {
        if (_thread is not null) return;

        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() => Run(ready))
        {
            IsBackground = true,
            Name = "DeskFence.MouseHook",
            Priority = ThreadPriority.AboveNormal,
        };
        _thread.Start();
        ready.Wait(TimeSpan.FromSeconds(2));
    }

    private void Run(ManualResetEventSlim ready)
    {
        _threadId = NativeMethods.GetCurrentThreadId();
        IntPtr module = GetModuleHandle(null);
        _hook = SetWindowsHookEx(WH_MOUSE_LL, _proc, module, 0);
        int error = Marshal.GetLastWin32Error();
        _kbHook = InputNativeMethods.SetWindowsHookEx(WH_KEYBOARD_LL, _kbProc, module, 0);
        ready.Set();

        if (_hook == IntPtr.Zero)
        {
            Services.Logger.Error($"WH_MOUSE_LL kurulamadı (Win32 hata {error}).");
            if (_kbHook != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_kbHook);
                _kbHook = IntPtr.Zero;
            }
            return;
        }

        // Kanca geri çağırmaları bu döngü mesaj beklerken teslim edilir. Yeniden oynatma (SendInput)
        // geri çağırmanın içinde değil, buradan yapılır.
        while (GetMessage(out MSG msg, IntPtr.Zero, 0, 0) > 0)
        {
            if (msg.hwnd == IntPtr.Zero && msg.message == WM_APP_REPLAY_CLICK)
            {
                ReplayClick(msg.wParam != IntPtr.Zero);
                continue;
            }
            if (msg.hwnd == IntPtr.Zero && msg.message == WM_APP_REPLAY_DOWN)
            {
                ReplayDownAt(msg.wParam != IntPtr.Zero, Unpack(msg.lParam));
                continue;
            }
            TranslateMessage(ref msg);
            DispatchMessage(ref msg);
        }

        if (_kbHook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_kbHook);
            _kbHook = IntPtr.Zero;
        }
        UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
    }

    private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode < 0)
            return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);

        var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
        bool injected = (info.flags & LLMHF_INJECTED) != 0;

        // Kendi yeniden oynattığımız tıklar olduğu gibi geçer.
        if (injected && info.dwExtraInfo == InjectMarker)
            return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);

        int msg = wParam.ToInt32();
        switch (msg)
        {
            case InputNativeMethods.WM_LBUTTONDOWN:
                if (injected) break;
                if (_reportButtonDowns) ButtonDown?.Invoke(info.pt.X, info.pt.Y);

                bool altHeld = IsKeyDown(VK_MENU);
                if (altHeld && _state == DragState.Idle && DragTrigger == DragCreateTrigger.AltLeftDrag
                    && IsDesktopSurface(info.pt))
                {
                    BeginPending(info.pt, right: false);
                    return (IntPtr)1; // Yut: sürükleme mi tık mı, bırakınca karar verilecek.
                }
                if (_doubleClickEnabled && !altHeld)
                    DetectDoubleClick(info);
                if (_marqueeEnabled && !altHeld && _state == DragState.Idle && IsDesktopSurface(info.pt))
                {
                    _marqueePending = true;
                    _marqueeActive = false;
                    _marqueeDownPoint = info.pt;
                }
                break;

            case WM_RBUTTONDOWN:
                if (injected) break;
                if (_reportButtonDowns) ButtonDown?.Invoke(info.pt.X, info.pt.Y);

                if (_state == DragState.Idle && DragTrigger == DragCreateTrigger.RightDrag && IsDesktopSurface(info.pt))
                {
                    BeginPending(info.pt, right: true);
                    return (IntPtr)1;
                }
                break;

            case WM_MBUTTONDOWN:
            case WM_XBUTTONDOWN:
                if (!injected && _reportButtonDowns) ButtonDown?.Invoke(info.pt.X, info.pt.Y);
                break;

            case WM_MOUSEWHEEL:
                if (!injected && _pageSwitchEnabled && IsKeyDown(VK_MENU)
                    && (IsDesktopSurface(info.pt) || IsOwnProcessPoint(info.pt)))
                {
                    short wheelDelta = unchecked((short)((info.mouseData >> 16) & 0xFFFF));
                    if (wheelDelta != 0)
                    {
                        PageSwitch?.Invoke(wheelDelta > 0 ? -1 : 1);
                        return (IntPtr)1; // Sayfa geçişinde alt pencere kaymasın.
                    }
                }
                break;

            case WM_MOUSEMOVE:
                OnMove(info.pt);
                break; // Hareket asla yutulmaz.

            case WM_LBUTTONUP:
                if (!injected && (_marqueePending || _marqueeActive))
                {
                    bool wasActive = _marqueeActive;
                    _marqueePending = false;
                    _marqueeActive = false;
                    if (wasActive)
                        MarqueeEnded?.Invoke();
                }
                if (injected || _state == DragState.Idle) break;
                if (_rightButton) break; // Sağ tuş sürüklemesi.

                DragState leftState = _state;
                _state = DragState.Idle;
                switch (leftState)
                {
                    case DragState.Pending:
                        PostThreadMessage(_threadId, WM_APP_REPLAY_CLICK, IntPtr.Zero, IntPtr.Zero);
                        return (IntPtr)1;
                    case DragState.Dragging:
                        DragEnded?.Invoke(info.pt.X, info.pt.Y);
                        return (IntPtr)1;
                }
                break;

            case WM_RBUTTONUP:
                if (injected || _state == DragState.Idle) break;
                if (!_rightButton) break; // Sol tuş sürüklemesi.

                DragState rightState = _state;
                _state = DragState.Idle;
                switch (rightState)
                {
                    case DragState.Pending:
                        // Sürüklenmedi: normal tık. Explorer'ın kendi menüsü/davranışı için yeniden oynat.
                        PostThreadMessage(_threadId, WM_APP_REPLAY_CLICK, (IntPtr)1, IntPtr.Zero);
                        return (IntPtr)1;
                    case DragState.Dragging:
                        DragEnded?.Invoke(info.pt.X, info.pt.Y);
                        return (IntPtr)1;
                    // Passthrough: Explorer basışı aldı; bırakış da ona gitsin.
                }
                break;
        }

        return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
    }

    private void DetectDoubleClick(MSLLHOOKSTRUCT info)
    {
        uint elapsed = unchecked(info.time - _lastDownTime);
        if (_lastDownTime != 0
            && elapsed <= _doubleClickTime
            && Math.Abs(info.pt.X - _lastDownPoint.X) <= _halfWidth
            && Math.Abs(info.pt.Y - _lastDownPoint.Y) <= _halfHeight)
        {
            _lastDownTime = 0; // Üçüncü tık yeni bir çiftin başlangıcı olsun.
            DoubleClick?.Invoke(info.pt.X, info.pt.Y);
        }
        else
        {
            _lastDownTime = info.time;
            _lastDownPoint = info.pt;
        }
    }

    private void BeginPending(POINT pt, bool right)
    {
        _state = DragState.Pending;
        _rightButton = right;
        _downPoint = pt;
        int gesture = Interlocked.Increment(ref _gesture);
        Volatile.Write(ref _classification, 0);

        // Boş alan mı simge mi? UI Otomasyonu yavaş olabilir: kancayı bekletme.
        ThreadPool.UnsafeQueueUserWorkItem(_ =>
        {
            bool empty;
            try
            {
                empty = _isEmptyDesktop(pt.X, pt.Y);
            }
            catch
            {
                empty = false;
            }
            if (Volatile.Read(ref _gesture) == gesture)
                Volatile.Write(ref _classification, empty ? 1 : 2);
        }, null);
    }

    private void OnMove(POINT pt)
    {
        if (_marqueeActive)
        {
            MarqueeMoved?.Invoke(pt.X, pt.Y);
        }
        else if (_marqueePending)
        {
            if (Math.Abs(pt.X - _marqueeDownPoint.X) >= _dragX || Math.Abs(pt.Y - _marqueeDownPoint.Y) >= _dragY)
            {
                _marqueePending = false;
                _marqueeActive = true;
                MarqueeStarted?.Invoke(_marqueeDownPoint.X, _marqueeDownPoint.Y);
                MarqueeMoved?.Invoke(pt.X, pt.Y);
            }
        }

        if (_state == DragState.Dragging)
        {
            DragMoved?.Invoke(pt.X, pt.Y);
            return;
        }
        if (_state != DragState.Pending) return;
        if (Math.Abs(pt.X - _downPoint.X) < _dragX && Math.Abs(pt.Y - _downPoint.Y) < _dragY) return;

        switch (Volatile.Read(ref _classification))
        {
            case 1:
                _state = DragState.Dragging;
                DragStarted?.Invoke(_downPoint.X, _downPoint.Y);
                DragMoved?.Invoke(pt.X, pt.Y);
                break;
            case 2:
                // Bir simgenin üstünde basılmıştı: Explorer'a basışı orada ver; simge sürükleme normal sürer.
                _state = DragState.Passthrough;
                PostThreadMessage(_threadId, WM_APP_REPLAY_DOWN, _rightButton ? (IntPtr)1 : IntPtr.Zero, Pack(_downPoint));
                break;
            // 0: sınıflandırma sürüyor; bir sonraki harekette tekrar bakılır.
        }
    }

    /// <summary>
    /// Noktadaki pencere masaüstü katmanına mı ait (Progman/WorkerW kökü, kendi pencerelerimiz değil)?
    /// Hızlı; simge/boş alan ayrımı yapmaz (o iş <see cref="BeginPending"/> içinde arka planda).
    /// </summary>
    private static bool IsDesktopSurface(POINT pt)
    {
        IntPtr hwnd = WindowFromPoint(pt);
        if (hwnd == IntPtr.Zero) return false;
        IntPtr root = GetAncestor(hwnd, GA_ROOT);
        if (root == IntPtr.Zero || GetClassName(root) is not ("Progman" or "WorkerW")) return false;
        NativeMethods.GetWindowThreadProcessId(root, out uint pid);
        if (pid == (uint)Environment.ProcessId) return false;
        return GetClassName(hwnd) is "Progman" or "WorkerW" or "SHELLDLL_DefView" or "SysListView32";
    }

    private static bool IsOwnProcessPoint(POINT pt)
    {
        IntPtr hwnd = WindowFromPoint(pt);
        if (hwnd == IntPtr.Zero) return false;
        IntPtr root = GetAncestor(hwnd, GA_ROOT);
        if (root == IntPtr.Zero) return false;
        NativeMethods.GetWindowThreadProcessId(root, out uint pid);
        return pid == (uint)Environment.ProcessId;
    }

    /// <summary>
    /// Masaüstü odaktayken Alt + Sol/Sağ Ok ile sayfa geçişi.
    /// Başka bir uygulama (tarayıcı, Explorer vb.) odaktayken asla müdahale etmez.
    /// </summary>
    private IntPtr KeyboardHookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && _pageSwitchEnabled)
        {
            int msg = wParam.ToInt32();
            if (msg is WM_SYSKEYDOWN or WM_KEYDOWN)
            {
                var info = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                bool injected = (info.flags & LLKHF_INJECTED) != 0;
                bool altDown = (info.flags & LLKHF_ALTDOWN) != 0 || IsKeyDown(VK_MENU);

                if (!injected && altDown && info.vkCode is VK_LEFT or VK_RIGHT
                    && !IsKeyDown(VK_CONTROL) && !IsKeyDown(VK_SHIFT)
                    && !IsKeyDown(VK_LWIN) && !IsKeyDown(VK_RWIN))
                {
                    IntPtr fg = GetForegroundWindow();
                    if (fg != IntPtr.Zero && GetClassName(fg) is "Progman" or "WorkerW")
                    {
                        PageSwitch?.Invoke(info.vkCode == VK_LEFT ? -1 : 1);
                        return (IntPtr)1;
                    }
                }
            }
        }
        return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
    }

    private static void ReplayClick(bool right)
    {
        var inputs = new INPUT[2];
        inputs[0] = MouseInput(right ? MOUSEEVENTF_RIGHTDOWN : MOUSEEVENTF_LEFTDOWN);
        inputs[1] = MouseInput(right ? MOUSEEVENTF_RIGHTUP : MOUSEEVENTF_LEFTUP);
        SendInput(2, inputs, Marshal.SizeOf<INPUT>());
    }

    private static void ReplayDownAt(bool right, POINT at)
    {
        if (!NativeMethods.GetCursorPos(out POINT now)) return;
        SetCursorPos(at.X, at.Y);
        SendInput(1, new[] { MouseInput(right ? MOUSEEVENTF_RIGHTDOWN : MOUSEEVENTF_LEFTDOWN) }, Marshal.SizeOf<INPUT>());
        SetCursorPos(now.X, now.Y);
    }

    private static INPUT MouseInput(uint flags) => new()
    {
        type = INPUT_MOUSE,
        mi = new MOUSEINPUT { dwFlags = flags, dwExtraInfo = InjectMarker },
    };

    private static IntPtr Pack(POINT p) => (IntPtr)(((long)p.Y << 32) | (uint)p.X);

    private static POINT Unpack(IntPtr v)
    {
        long l = v.ToInt64();
        return new POINT { X = unchecked((int)(l & 0xFFFFFFFF)), Y = unchecked((int)(l >> 32)) };
    }

    public void Dispose()
    {
        if (_threadId != 0)
            PostThreadMessage(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        _thread?.Join(TimeSpan.FromSeconds(1));
        _thread = null;
        _threadId = 0;
    }
}

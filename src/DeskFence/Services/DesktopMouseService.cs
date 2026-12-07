using System.Windows.Threading;
using DeskFence.Models;
using DeskFence.Native;

namespace DeskFence.Services;

/// <summary>
/// Paylaşılan fare kancasının (<see cref="DesktopMouseHook"/>) UI tarafı.
/// Akış: kanca iş parçacığı (yalnızca zamanlama/mesafe/pencere sınıfı) → iş parçacığı havuzu (UIA isabet
/// testi) → UI iş parçacığı (olaylar). Hiçbir adım kanca geri çağırmasını bekletmez.
/// Kanca yalnızca bir özellik onu gerektirdiğinde kuruludur (Quick-Hide, çizim, açık Peek).
/// </summary>
internal sealed class DesktopMouseService : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private DesktopMouseHook? _hook;
    private int _classifying; // 0/1: önceki isabet testi bitmeden gelen çift tıklar atılır.

    private bool _quickHide;
    private DragCreateTrigger _dragTrigger;
    private bool _peek;
    private bool _pageSwitch;
    private long _lastPageSwitchTick;

    // Sürükleme olaylarını UI'ya birleştirerek aktarmak için (kanca iş parçacığı yazar).
    private long _latestMove;
    private int _movePosted;

    public DesktopMouseService(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
    }

    /// <summary>Boş masaüstüne çift tıklandı (UI iş parçacığında).</summary>
    public event EventHandler? QuickHideTriggered;

    /// <summary>Peek açıkken bir fare tuşuna basıldı (fiziksel ekran noktası, UI iş parçacığında).</summary>
    public event Action<int, int>? ButtonDown;

    public event Action<int, int>? DragStarted;
    public event Action<int, int>? DragMoved;
    public event Action<int, int>? DragEnded;

    /// <summary>Masaüstü sayfası değiştirme isteği: -1 önceki, +1 sonraki (UI iş parçacığında).</summary>
    public event Action<int>? PageSwitchRequested;

    public bool IsQuickHideActive => _quickHide && _hook?.IsInstalled == true;

    public void Configure(bool quickHide, DragCreateTrigger dragTrigger, bool peek, bool pageSwitch)
    {
        _quickHide = quickHide;
        _dragTrigger = dragTrigger;
        _peek = peek;
        _pageSwitch = pageSwitch;

        bool needed = quickHide || dragTrigger != DragCreateTrigger.Off || peek || pageSwitch;
        if (needed && _hook is null)
        {
            _hook = new DesktopMouseHook(DesktopHitTest.IsEmptyDesktop);
            _hook.DoubleClick += OnDoubleClick;
            _hook.ButtonDown += OnButtonDown;
            _hook.DragStarted += (x, y) => _dispatcher.BeginInvoke(() => DragStarted?.Invoke(x, y));
            _hook.DragMoved += OnDragMoved;
            _hook.DragEnded += (x, y) => _dispatcher.BeginInvoke(() => DragEnded?.Invoke(x, y));
            _hook.PageSwitch += OnPageSwitch;
            ApplyFlags();
            _hook.Start();
            if (_hook.IsInstalled)
                Logger.Info("Masaüstü fare kancası kuruldu.");
            else
                Logger.Error("Masaüstü fare kancası kurulamadı; Quick-Hide ve çizim devre dışı.");
        }
        else if (!needed && _hook is not null)
        {
            _hook.Dispose();
            _hook = null;
            Logger.Info("Masaüstü fare kancası kaldırıldı.");
        }
        else
        {
            ApplyFlags();
        }
    }

    private void ApplyFlags()
    {
        if (_hook is null) return;
        _hook.DoubleClickEnabled = _quickHide;
        _hook.DragTrigger = _dragTrigger;
        _hook.ReportButtonDowns = _peek;
        _hook.PageSwitchEnabled = _pageSwitch;
    }

    /// <summary>KANCA İŞ PARÇACIĞINDA: hızlı tekerlek dönüşünde arka arkaya sayfa atlamasını engeller.</summary>
    private void OnPageSwitch(int direction)
    {
        long now = Environment.TickCount64;
        long prev = Interlocked.Read(ref _lastPageSwitchTick);
        if (now - prev < 160) return;
        Interlocked.Exchange(ref _lastPageSwitchTick, now);
        _dispatcher.BeginInvoke(() => PageSwitchRequested?.Invoke(direction));
    }

    /// <summary>KANCA İŞ PARÇACIĞINDA: yalnızca kuyruğa atar.</summary>
    private void OnDoubleClick(int x, int y)
    {
        if (Interlocked.Exchange(ref _classifying, 1) == 1) return;
        ThreadPool.UnsafeQueueUserWorkItem(_ => Classify(x, y), null);
    }

    private void Classify(int x, int y)
    {
        try
        {
            bool empty = DesktopHitTest.IsEmptyDesktop(x, y);
            Logger.Info($"Çift tık ({x},{y}): boş masaüstü = {empty}");
            if (empty)
                _dispatcher.BeginInvoke(() => QuickHideTriggered?.Invoke(this, EventArgs.Empty));
        }
        catch (Exception ex)
        {
            Logger.Error("Quick-Hide isabet testi başarısız.", ex);
        }
        finally
        {
            Volatile.Write(ref _classifying, 0);
        }
    }

    /// <summary>KANCA İŞ PARÇACIĞINDA.</summary>
    private void OnButtonDown(int x, int y) => _dispatcher.BeginInvoke(() => ButtonDown?.Invoke(x, y));

    /// <summary>KANCA İŞ PARÇACIĞINDA: her hareketi ayrı ayrı göndermek yerine yalnızca en sonuncusunu iletir.</summary>
    private void OnDragMoved(int x, int y)
    {
        Interlocked.Exchange(ref _latestMove, ((long)y << 32) | (uint)x);
        if (Interlocked.Exchange(ref _movePosted, 1) == 1) return;
        _dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
        {
            Volatile.Write(ref _movePosted, 0);
            long v = Interlocked.Read(ref _latestMove);
            DragMoved?.Invoke(unchecked((int)(v & 0xFFFFFFFF)), unchecked((int)(v >> 32)));
        });
    }

    public void Dispose()
    {
        _hook?.Dispose();
        _hook = null;
    }
}

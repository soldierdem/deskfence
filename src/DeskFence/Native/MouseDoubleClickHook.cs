using System.Runtime.InteropServices;
using static DeskFence.Native.NativeMethods;

namespace DeskFence.Native;

/// <summary>
/// Sistem genelinde sol tık çift tıklamalarını yakalayan WH_MOUSE_LL kancası.
/// <para>
/// Performans: Düşük seviyeli kancalar, kancayı kuran iş parçacığında ve TÜM fare hareketleri için
/// çağrılır; geri çağırma yavaşlarsa sistemin tamamında fare takılır ve Windows kancayı sessizce
/// kaldırır. Bu yüzden kanca UI iş parçacığında değil, yalnızca bu işe ayrılmış kendi mesaj döngüsü
/// olan bir iş parçacığında kurulur. Geri çağırmada sadece birkaç tamsayı karşılaştırması yapılır;
/// pencere sorgulama gibi her türlü iş <see cref="DoubleClick"/> dinleyicisinde başka iş parçacığına
/// aktarılmalıdır.
/// </para>
/// </summary>
internal sealed class MouseDoubleClickHook : IDisposable
{
    private readonly LowLevelMouseProc _proc; // GC toplamasın diye alan olarak tutulur.
    private readonly uint _doubleClickTime;
    private readonly int _halfWidth;
    private readonly int _halfHeight;

    private Thread? _thread;
    private uint _threadId;
    private IntPtr _hook;

    // Yalnızca kanca iş parçacığından erişilir.
    private uint _lastDownTime;
    private POINT _lastDownPoint;

    public MouseDoubleClickHook()
    {
        _proc = HookProc;
        _doubleClickTime = GetDoubleClickTime();
        _halfWidth = Math.Max(1, GetSystemMetrics(SM_CXDOUBLECLK) / 2);
        _halfHeight = Math.Max(1, GetSystemMetrics(SM_CYDOUBLECLK) / 2);
    }

    /// <summary>
    /// Çift tık (fiziksel ekran koordinatları). KANCA İŞ PARÇACIĞINDA tetiklenir:
    /// dinleyici hiçbir şekilde bloklamamalı, işi hemen kuyruğa aktarmalıdır.
    /// </summary>
    public event Action<int, int>? DoubleClick;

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
        _threadId = GetCurrentThreadId();
        _hook = SetWindowsHookEx(WH_MOUSE_LL, _proc, GetModuleHandle(null), 0);
        int error = Marshal.GetLastWin32Error();
        ready.Set();

        if (_hook == IntPtr.Zero)
        {
            Services.Logger.Error($"WH_MOUSE_LL kurulamadı (Win32 hata {error}).");
            return;
        }

        // Kanca geri çağırmaları bu döngü mesaj beklerken teslim edilir.
        while (GetMessage(out MSG msg, IntPtr.Zero, 0, 0) > 0)
        {
            TranslateMessage(ref msg);
            DispatchMessage(ref msg);
        }

        UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
    }

    private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && wParam == (IntPtr)WM_LBUTTONDOWN)
        {
            var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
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

        return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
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

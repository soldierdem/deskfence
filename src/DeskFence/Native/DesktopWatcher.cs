using static DeskFence.Native.NativeMethods;

namespace DeskFence.Native;

/// <summary>
/// Süreç dışı (WINEVENT_OUTOFCONTEXT) WinEvent dinleyicisi. Explorer'a hiçbir DLL yüklenmez;
/// olaylar bu uygulamanın UI iş parçacığının mesaj döngüsüne teslim edilir.
/// <list type="bullet">
/// <item>Masaüstü öne geldiğinde (Win+D, masaüstüne tıklama) <see cref="DesktopActivated"/>.</item>
/// <item>Bu süreçteki bir pencere küçültülmeye başladığında <see cref="OwnWindowMinimizing"/>.</item>
/// </list>
/// </summary>
internal sealed class DesktopWatcher : IDisposable
{
    // GC'nin delegeleri toplamaması için alan olarak tutulur.
    private readonly WinEventDelegate _foregroundProc;
    private readonly WinEventDelegate _minimizeProc;
    private IntPtr _foregroundHook;
    private IntPtr _minimizeHook;

    public DesktopWatcher()
    {
        _foregroundProc = OnForeground;
        _minimizeProc = OnMinimizeStart;
    }

    public event EventHandler? DesktopActivated;
    public event EventHandler<IntPtr>? OwnWindowMinimizing;

    public void Start()
    {
        if (_foregroundHook != IntPtr.Zero) return;

        _foregroundHook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND,
            IntPtr.Zero, _foregroundProc, 0, 0, WINEVENT_OUTOFCONTEXT);

        uint pid = (uint)Environment.ProcessId;
        _minimizeHook = SetWinEventHook(EVENT_SYSTEM_MINIMIZESTART, EVENT_SYSTEM_MINIMIZESTART,
            IntPtr.Zero, _minimizeProc, pid, 0, WINEVENT_OUTOFCONTEXT);
    }

    private void OnForeground(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (DesktopShell.IsDesktopWindow(hwnd))
            DesktopActivated?.Invoke(this, EventArgs.Empty);
    }

    private void OnMinimizeStart(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (idObject == 0) // OBJID_WINDOW
            OwnWindowMinimizing?.Invoke(this, hwnd);
    }

    public void Dispose()
    {
        if (_foregroundHook != IntPtr.Zero) UnhookWinEvent(_foregroundHook);
        if (_minimizeHook != IntPtr.Zero) UnhookWinEvent(_minimizeHook);
        _foregroundHook = _minimizeHook = IntPtr.Zero;
    }
}

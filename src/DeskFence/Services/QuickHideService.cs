using System.Windows.Threading;
using DeskFence.Native;

namespace DeskFence.Services;

/// <summary>
/// Quick-Hide: boş masaüstüne çift tıklamayı algılar.
/// Akış: kanca iş parçacığı (yalnızca zamanlama/mesafe) → iş parçacığı havuzu (pencere/UIA isabet
/// testi) → UI iş parçacığı (<see cref="Triggered"/>). Hiçbir adım kanca geri çağırmasını bekletmez.
/// </summary>
internal sealed class QuickHideService : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private MouseDoubleClickHook? _hook;
    private int _classifying; // 0/1: önceki isabet testi bitmeden gelen çift tıklar atılır.

    public QuickHideService(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
    }

    /// <summary>Boş masaüstüne çift tıklandı (UI iş parçacığında).</summary>
    public event EventHandler? Triggered;

    public bool IsEnabled => _hook is not null;

    public void SetEnabled(bool enabled)
    {
        if (enabled == IsEnabled) return;

        if (enabled)
        {
            _hook = new MouseDoubleClickHook();
            _hook.DoubleClick += OnDoubleClick;
            _hook.Start();
            if (_hook.IsInstalled)
                Logger.Info("Quick-Hide fare kancası kuruldu.");
            else
                Logger.Error("Quick-Hide fare kancası kurulamadı; özellik devre dışı.");
        }
        else
        {
            _hook!.DoubleClick -= OnDoubleClick;
            _hook.Dispose();
            _hook = null;
        }
    }

    /// <summary>KANCA İŞ PARÇACIĞINDA çalışır: yalnızca kuyruğa atar ve hemen döner.</summary>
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
                _dispatcher.BeginInvoke(() => Triggered?.Invoke(this, EventArgs.Empty));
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

    public void Dispose() => SetEnabled(false);
}

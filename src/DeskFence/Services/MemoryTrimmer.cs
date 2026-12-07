using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace DeskFence.Services;

/// <summary>
/// Boşta bellek ayak izini küçültür. DeskFence günün çoğunda hiçbir şey yapmadan masaüstünde durur;
/// açılışta (WPF, kabuk API'leri, simge yükleme) dokunulan ama sonra gerekmeyen sayfalar çalışma
/// kümesinde kalır. Ağır bir işten sonra tek seferlik sıkıştırmalı GC ve çalışma kümesi kırpması yapılır.
/// <para>
/// Zamanlayıcı tek seferliktir ve iş bitince durur: boştayken uyanma (CPU) yok. Kırpılan sayfalar
/// sistemin bekleme listesine gider; gerekirse diskten değil bellekten, hızla geri gelir.
/// </para>
/// </summary>
internal static class MemoryTrimmer
{
    private static DispatcherTimer? _timer;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr minimum, IntPtr maximum);

    /// <summary>Gecikmeden sonra bir kez kırpar; bu arada tekrar çağrılırsa süre baştan başlar. UI iş parçacığında.</summary>
    public static void TrimSoon(TimeSpan delay)
    {
        if (_timer is null)
        {
            _timer = new DispatcherTimer(DispatcherPriority.ApplicationIdle);
            _timer.Tick += (_, _) =>
            {
                _timer!.Stop();
                Trim();
            };
        }
        _timer.Stop();
        _timer.Interval = delay;
        _timer.Start();
    }

    public static void Cancel() => _timer?.Stop();

    private static void Trim()
    {
        try
        {
            long before = Environment.WorkingSet;
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);

            using Process self = Process.GetCurrentProcess();
            SetProcessWorkingSetSize(self.Handle, -1, -1);

            Logger.Info($"Bellek kırpıldı: çalışma kümesinden {before / (1024 * 1024)} MB boşaltıldı, " +
                        $"yönetilen yığın {GC.GetTotalMemory(false) / (1024 * 1024)} MB.");
        }
        catch (Exception ex)
        {
            Logger.Error("Bellek kırpma başarısız.", ex);
        }
    }
}

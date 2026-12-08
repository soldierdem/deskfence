using System.Windows;
using System.Windows.Threading;
using DeskFence.Services;

namespace DeskFence;

public partial class App : Application
{
    private const string SingleInstanceName = @"Local\DeskFence.SingleInstance";
    private const string ExitSignalName = @"Local\DeskFence.ExitSignal";

    private Mutex? _singleInstance;
    private EventWaitHandle? _exitSignal;
    private RegisteredWaitHandle? _exitWait;
    private FenceManager? _manager;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Kurulum / güncelleme / kaldırma aracı çalışan DeskFence'i güvenle kapatmak için "--exit" kullanır.
        if (e.Args.Any(a => string.Equals(a, "--exit", StringComparison.OrdinalIgnoreCase)))
        {
            SignalRunningInstanceToExit();
            Shutdown();
            return;
        }

        _singleInstance = new Mutex(initiallyOwned: true, SingleInstanceName, out bool createdNew);
        if (!createdNew)
        {
            // Zaten çalışıyor; ikinci kopya sessizce çıkar.
            _singleInstance.Dispose();
            _singleInstance = null;
            Shutdown();
            return;
        }

        _exitSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ExitSignalName);
        _exitWait = ThreadPool.RegisterWaitForSingleObject(_exitSignal, (_, _) =>
        {
            Dispatcher.BeginInvoke(() => _manager?.Exit());
        }, null, Timeout.Infinite, executeOnlyOnce: true);

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            Logger.Error("İşlenmeyen hata (AppDomain).", args.ExceptionObject as Exception);

        _manager = new FenceManager(new LayoutPersistence());
        _manager.Start();
    }

    private static void SignalRunningInstanceToExit()
    {
        try
        {
            if (EventWaitHandle.TryOpenExisting(ExitSignalName, out EventWaitHandle? ev))
            {
                using (ev)
                    ev.Set();

                // Çalışan örneğin ayarları kaydedip çıkması için kısa süre bekle.
                for (int i = 0; i < 30; i++)
                {
                    if (!Mutex.TryOpenExisting(SingleInstanceName, out Mutex? m))
                        break;
                    m.Dispose();
                    Thread.Sleep(100);
                }
            }
        }
        catch
        {
            // En iyi çaba ile kapatma isteği gönderildi.
        }
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        _manager?.PrepareForSessionEnd();
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _exitWait?.Unregister(null);
        _exitWait = null;
        _exitSignal?.Dispose();
        _exitSignal = null;

        if (_manager is not null)
        {
            _manager.PrepareForSessionEnd();
            _manager.Dispose();
        }

        _singleInstance?.ReleaseMutex();
        _singleInstance?.Dispose();
        base.OnExit(e);
    }

    private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        // Masaüstü bileşeni tek bir hatayla kaybolmamalı: günlüğe yaz ve devam et.
        Logger.Error("İşlenmeyen UI hatası.", e.Exception);
        e.Handled = true;
    }
}

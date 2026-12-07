using System.Windows;
using System.Windows.Threading;
using DeskFence.Services;

namespace DeskFence;

public partial class App : Application
{
    private Mutex? _singleInstance;
    private FenceManager? _manager;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstance = new Mutex(initiallyOwned: true, @"Local\DeskFence.SingleInstance", out bool createdNew);
        if (!createdNew)
        {
            // Zaten çalışıyor; ikinci kopya sessizce çıkar.
            _singleInstance.Dispose();
            _singleInstance = null;
            Shutdown();
            return;
        }

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            Logger.Error("İşlenmeyen hata (AppDomain).", args.ExceptionObject as Exception);

        _manager = new FenceManager(new LayoutPersistence());
        _manager.Start();
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        _manager?.PrepareForSessionEnd();
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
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

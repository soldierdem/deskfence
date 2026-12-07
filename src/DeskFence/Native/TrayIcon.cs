using System.Runtime.InteropServices;
using System.Windows.Interop;
using static DeskFence.Native.ShellTrayNativeMethods;

namespace DeskFence.Native;

/// <summary>
/// Bildirim alanı (sistem tepsisi) ikonu: doğrudan Shell_NotifyIcon ile, WinForms bağımlılığı olmadan.
/// Gizli bir yardımcı pencere tepsi mesajlarını alır; Explorer yeniden başlarsa (TaskbarCreated) ikon
/// yeniden eklenir, DPI değişirse doğru boyutta yeniden yüklenir.
/// </summary>
internal sealed class TrayIcon : IDisposable
{
    private const int CallbackMessage = WM_APP + 1;
    private const int NIN_SELECT = 0x0400;     // WM_USER + 0
    private const int NIN_KEYSELECT = 0x0401;  // NIN_SELECT | NINF_KEY
    private static readonly uint WM_TASKBARCREATED = NativeMethods.RegisterWindowMessage("TaskbarCreated");
    private const int WM_DPICHANGED = 0x02E0;

    private readonly HwndSource _window;
    private IntPtr _icon;
    private string _tip;
    private bool _added;
    private bool _disposed;

    public TrayIcon(string tip)
    {
        _tip = tip;
        // Görünmez, görev çubuğunda olmayan yardımcı pencere. Menü açılırken öne alınabilsin diye
        // "yalnızca mesaj" penceresi değil, gerçek (gizli) bir üst düzey pencere.
        var parameters = new HwndSourceParameters("DeskFence.Tray")
        {
            WindowStyle = unchecked((int)0x80000000), // WS_POPUP, WS_VISIBLE yok
            ExtendedWindowStyle = 0x00000080,         // WS_EX_TOOLWINDOW
            Width = 0,
            Height = 0,
            PositionX = -32000,
            PositionY = -32000,
        };
        _window = new HwndSource(parameters);
        _window.AddHook(WndProc);
        LoadIcon();
        Add();
    }

    /// <summary>Sağ tık (veya klavyeyle menü): menü gösterilmeli. UI iş parçacığında.</summary>
    public event EventHandler? MenuRequested;

    /// <summary>Sol çift tık.</summary>
    public event EventHandler? DoubleClick;

    /// <summary>
    /// Sol tek tık (NIN_SELECT) veya klavyeyle seçim (NIN_KEYSELECT; argüman true). Çift tıkın ilk tıkı da
    /// bu olayı üretir; ayırt etmek dinleyicinin işidir (çift tık süresi kadar bekleyip iptal edebilir).
    /// </summary>
    public event EventHandler<bool>? Select;

    public IntPtr Handle => _window.Handle;

    /// <summary>Fare üstündeyken görünen ipucu (en fazla 127 karakter).</summary>
    public string ToolTip
    {
        get => _tip;
        set
        {
            _tip = value.Length > 127 ? value[..127] : value;
            if (_added) Update(NIM_MODIFY);
        }
    }

    /// <summary>
    /// Menü açılmadan hemen önce çağrılır: yardımcı pencereyi öne alır. Böylece menünün dışına
    /// tıklanınca menü kapanır ve klavyeyle gezinilebilir (bilinen Windows tepsi davranışı).
    /// </summary>
    public void PrepareForMenu() => SetForegroundWindow(Handle);

    /// <summary>Menü kapandıktan sonra: Windows'un tepsi odağını düzgün bırakması için boş mesaj.</summary>
    public void MenuClosed() => PostMessage(Handle, WM_NULL, IntPtr.Zero, IntPtr.Zero);

    private void Add()
    {
        _added = Update(NIM_ADD);
        if (_added)
        {
            var data = NewData();
            data.uVersion = NOTIFYICON_VERSION_4;
            Shell_NotifyIcon(NIM_SETVERSION, ref data);
        }
    }

    private bool Update(uint message)
    {
        var data = NewData();
        data.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP;
        data.uCallbackMessage = CallbackMessage;
        data.hIcon = _icon;
        data.szTip = _tip;
        return Shell_NotifyIcon(message, ref data);
    }

    private NOTIFYICONDATA NewData() => new()
    {
        cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
        hWnd = Handle,
        uID = 1,
        szTip = string.Empty,
        szInfo = string.Empty,
        szInfoTitle = string.Empty,
    };

    /// <summary>Uygulama EXE'sindeki ikonu, bildirim alanının o anki DPI'sına uygun boyutta yükler.</summary>
    private void LoadIcon()
    {
        uint dpi = GetDpiForSystem();
        int cx = GetSystemMetricsForDpi(SM_CXSMICON, dpi);
        int cy = GetSystemMetricsForDpi(SM_CYSMICON, dpi);

        IntPtr icon = LoadImage(NativeMethods.GetModuleHandle(null), (IntPtr)IDI_APPLICATION_ICON, IMAGE_ICON, cx, cy, LR_DEFAULTCOLOR);
        if (icon == IntPtr.Zero && Environment.ProcessPath is string exe)
        {
            var small = new IntPtr[1];
            if (ExtractIconEx(exe, 0, null, small, 1) > 0)
                icon = small[0];
        }

        IntPtr old = _icon;
        _icon = icon;
        if (old != IntPtr.Zero) DestroyIcon(old);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == CallbackMessage)
        {
            // NOTIFYICON_VERSION_4: olay lParam'ın alt kelimesinde.
            int evt = lParam.ToInt32() & 0xFFFF;
            switch (evt)
            {
                case WM_CONTEXTMENU: // Sürüm 4'te sağ tık ve klavye (Shift+F10/menü tuşu) bu olayla gelir.
                    MenuRequested?.Invoke(this, EventArgs.Empty);
                    break;
                case WM_LBUTTONDBLCLK:
                    DoubleClick?.Invoke(this, EventArgs.Empty);
                    break;
                case NIN_SELECT:
                    Select?.Invoke(this, false);
                    break;
                case NIN_KEYSELECT:
                    Select?.Invoke(this, true);
                    break;
            }
            handled = true;
            return IntPtr.Zero;
        }

        if (WM_TASKBARCREATED != 0 && msg == (int)WM_TASKBARCREATED)
        {
            // Explorer yeniden başladı: tepsi boşaldı, ikonu yeniden ekle.
            _added = false;
            Add();
        }
        else if (msg == WM_DPICHANGED && !_disposed)
        {
            LoadIcon();
            if (_added) Update(NIM_MODIFY);
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_added)
        {
            var data = NewData();
            Shell_NotifyIcon(NIM_DELETE, ref data);
            _added = false;
        }
        _window.RemoveHook(WndProc);
        _window.Dispose();
        if (_icon != IntPtr.Zero) DestroyIcon(_icon);
        _icon = IntPtr.Zero;
    }
}

using System.Runtime.InteropServices;
using System.Windows.Interop;
using static DeskFence.Native.NativeMethods;

namespace DeskFence.Native;

/// <summary>
/// Bir WPF penceresini "masaüstü katmanına" sabitler:
/// <list type="bullet">
/// <item>WS_EX_TOOLWINDOW: Görev Çubuğu ve Alt+Tab'dan gizler.</item>
/// <item>Sahip (owner) = masaüstü penceresi: Win+D'de masaüstüyle birlikte görünür kalır.</item>
/// <item>WM_WINDOWPOSCHANGING: her z-sırası değişikliğini HWND_BOTTOM'a çevirir.</item>
/// <item>Küçültme / büyütme / gizleme isteklerini engeller.</item>
/// </list>
/// </summary>
internal sealed class DesktopPin : IDisposable
{
    private static readonly uint WM_TASKBARCREATED = RegisterWindowMessage("TaskbarCreated");

    private readonly HwndSource _source;

    public DesktopPin(HwndSource source)
    {
        _source = source;
        _source.AddHook(WndProc);
    }

    public IntPtr Handle => _source.Handle;

    /// <summary>Kullanıcı sürükleme/boyutlandırmaya başladı.</summary>
    public event EventHandler? SizeMoveStarted;

    /// <summary>Kullanıcı sürükleme/boyutlandırmayı bitirdi.</summary>
    public event EventHandler? SizeMoveEnded;

    /// <summary>Stilleri uygular ve pencereyi masaüstüne bağlar. SourceInitialized içinde çağrılmalı.</summary>
    public void Attach()
    {
        IntPtr hwnd = Handle;

        long ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
        ex = (ex | WS_EX_TOOLWINDOW) & ~WS_EX_APPWINDOW & ~WS_EX_TOPMOST;
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(ex));

        // Küçült/büyüt kutusu olmayan pencereler "Tümünü küçült" (Win+M) işlemlerine katılmaz.
        long style = GetWindowLongPtr(hwnd, GWL_STYLE).ToInt64();
        style &= ~(WS_MINIMIZEBOX | WS_MAXIMIZEBOX);
        SetWindowLongPtr(hwnd, GWL_STYLE, new IntPtr(style));

        AttachToDesktop();

        SetWindowPos(hwnd, HWND_BOTTOM, 0, 0, 0, 0,
            SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_FRAMECHANGED | SWP_NOOWNERZORDER);
    }

    /// <summary>
    /// Pencerenin sahibini masaüstü penceresi yapar. Sahipli pencereler daima sahiplerinin üstünde durur;
    /// Win+D masaüstünü öne aldığında fence de onunla birlikte gelir. Explorer yeniden başlarsa tekrar çağrılır.
    /// </summary>
    public void AttachToDesktop()
    {
        if (IsRaised) return; // Peek sırasında sahipsiz kalmalı; Lower() yeniden bağlar.
        IntPtr host = DesktopShell.FindDesktopHost();
        if (host == IntPtr.Zero) return;

        IntPtr currentOwner = GetWindowLongPtr(Handle, GWLP_HWNDPARENT);
        if (currentOwner != host)
            SetWindowLongPtr(Handle, GWLP_HWNDPARENT, host);
    }

    /// <summary>Sahip penceresi hâlâ geçerli ve doğru masaüstü penceresi mi?</summary>
    public bool IsAttachedToDesktop()
    {
        IntPtr owner = GetWindowLongPtr(Handle, GWLP_HWNDPARENT);
        return owner != IntPtr.Zero && IsWindow(owner) && owner == DesktopShell.FindDesktopHost();
    }

    /// <summary>
    /// Win+D vb. sonrası pencere bir şekilde küçültülmüş/gizlenmişse etkinleştirmeden geri getirir
    /// ve masaüstünün hemen üstüne yerleştirir.
    /// </summary>
    public void EnsureVisibleOnDesktop()
    {
        IntPtr hwnd = Handle;
        if (!IsAttachedToDesktop())
            AttachToDesktop();

        if (IsIconic(hwnd))
            ShowWindow(hwnd, SW_SHOWNOACTIVATE);
        else if (!IsWindowVisible(hwnd))
            ShowWindow(hwnd, SW_SHOWNA);
    }

    /// <summary>
    /// Gizlenmeye izin verilsin mi? Normalde false: Win+D vb. pencereyi gizleyemez.
    /// Kasıtlı kapanışta ve Quick-Hide sırasında true yapılır.
    /// </summary>
    public bool HideAllowed { get; set; }

    /// <summary>Peek açık: pencere geçici olarak tüm pencerelerin üstünde; z-sırası en alta zorlanmaz.</summary>
    public bool IsRaised { get; private set; }

    /// <summary>
    /// Peek: pencereyi masaüstü katmanından çıkarıp en üste (topmost) alır. Önce sahiplik kaldırılır:
    /// sahibi masaüstü olan bir pencereyi topmost yapmak sahibini de etkileyebilir; masaüstü penceresinin
    /// öne gelmesi istenmez.
    /// </summary>
    public void Raise()
    {
        IntPtr hwnd = Handle;
        IsRaised = true;
        SetWindowLongPtr(hwnd, GWLP_HWNDPARENT, IntPtr.Zero);
        SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    /// <summary>Peek bitti: topmost kaldırılır, masaüstüne yeniden bağlanır ve en alta iner.</summary>
    public void Lower()
    {
        if (!IsRaised) return;
        IntPtr hwnd = Handle;
        SetWindowPos(hwnd, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        IsRaised = false;
        AttachToDesktop();
        SetWindowPos(hwnd, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case WM_WINDOWPOSCHANGING:
                OnWindowPosChanging(lParam);
                break;

            case WM_SYSCOMMAND:
                int cmd = wParam.ToInt32() & 0xFFF0;
                if (cmd is SC_MINIMIZE or SC_MAXIMIZE)
                {
                    handled = true; // Fence asla küçülmez/büyümez.
                    return IntPtr.Zero;
                }
                break;

            case WM_ENTERSIZEMOVE:
                SizeMoveStarted?.Invoke(this, EventArgs.Empty);
                break;

            case WM_EXITSIZEMOVE:
                SizeMoveEnded?.Invoke(this, EventArgs.Empty);
                break;

            default:
                if (WM_TASKBARCREATED != 0 && msg == (int)WM_TASKBARCREATED)
                {
                    // Explorer yeniden başladı: yeni masaüstü penceresine tekrar bağlan.
                    AttachToDesktop();
                    EnsureVisibleOnDesktop();
                }
                break;
        }

        return IntPtr.Zero;
    }

    private void OnWindowPosChanging(IntPtr lParam)
    {
        var wp = Marshal.PtrToStructure<WINDOWPOS>(lParam);
        bool changed = false;

        // Her z-sırası değişikliğini (tıklayıp etkinleştirme dahil) en alta çevir.
        // Sahibimiz masaüstü olduğundan sistem bizi yine de onun hemen üstünde tutar. Peek sırasında değil.
        if (!IsRaised && (wp.flags & SWP_NOZORDER) == 0 && wp.hwndInsertAfter != HWND_BOTTOM)
        {
            wp.hwndInsertAfter = HWND_BOTTOM;
            wp.flags |= SWP_NOOWNERZORDER; // Masaüstü penceresini (sahibi) öne taşıma.
            changed = true;
        }

        // Kasıtlı kapanış dışında gizlenmeyi engelle.
        if (!HideAllowed && (wp.flags & SWP_HIDEWINDOW) != 0)
        {
            wp.flags &= ~SWP_HIDEWINDOW;
            changed = true;
        }

        if (changed)
            Marshal.StructureToPtr(wp, lParam, false);
    }

    public void Dispose()
    {
        _source.RemoveHook(WndProc);
    }
}

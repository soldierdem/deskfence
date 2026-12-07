using System.Text;
using System.Windows.Input;
using System.Windows.Interop;
using static DeskFence.Native.InputNativeMethods;

namespace DeskFence.Native;

/// <summary>Kısayol: değiştirici tuşlar + bir tuş. Metin biçimi "Ctrl+Alt+Shift+Win+Key" (Key = WPF Key adı).</summary>
public readonly record struct HotKeyGesture(bool Ctrl, bool Alt, bool Shift, bool Win, Key Key)
{
    public static bool TryParse(string? text, out HotKeyGesture gesture)
    {
        gesture = default;
        if (string.IsNullOrWhiteSpace(text)) return false;

        bool ctrl = false, alt = false, shift = false, win = false;
        Key key = Key.None;
        foreach (string raw in text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (raw.ToLowerInvariant())
            {
                case "ctrl": case "control": ctrl = true; break;
                case "alt": alt = true; break;
                case "shift": shift = true; break;
                case "win": case "windows": win = true; break;
                default:
                    if (!Enum.TryParse(raw, ignoreCase: true, out key)) return false;
                    break;
            }
        }
        if (key == Key.None || !(ctrl || alt || shift || win)) return false;
        gesture = new HotKeyGesture(ctrl, alt, shift, win, key);
        return true;
    }

    /// <summary>Kalıcı (layout.json) biçim.</summary>
    public override string ToString()
    {
        var sb = new StringBuilder();
        if (Ctrl) sb.Append("Ctrl+");
        if (Alt) sb.Append("Alt+");
        if (Shift) sb.Append("Shift+");
        if (Win) sb.Append("Win+");
        sb.Append(Key);
        return sb.ToString();
    }

    /// <summary>Kullanıcıya gösterilen biçim: tuşun o anki klavye düzenindeki karakteri ("Alt+\"").</summary>
    public string ToDisplayString()
    {
        var sb = new StringBuilder();
        if (Ctrl) sb.Append("Ctrl+");
        if (Alt) sb.Append("Alt+");
        if (Shift) sb.Append("Shift+");
        if (Win) sb.Append("Win+");
        sb.Append(KeyLabel(Key));
        return sb.ToString();
    }

    public uint Modifiers => (Ctrl ? MOD_CONTROL : 0) | (Alt ? MOD_ALT : 0) | (Shift ? MOD_SHIFT : 0) | (Win ? MOD_WIN : 0);

    public uint VirtualKey => (uint)KeyInterop.VirtualKeyFromKey(Key);

    private static string KeyLabel(Key key)
    {
        switch (key)
        {
            case Key.Space: return "Boşluk";
            case Key.Return: return "Enter";
            case Key.Escape: return "Esc";
            case Key.Back: return "Geri Al";
            case Key.Tab: return "Tab";
        }
        if (key is >= Key.D0 and <= Key.D9) return ((char)('0' + (key - Key.D0))).ToString();
        if (key is >= Key.A and <= Key.Z || key.ToString().StartsWith("Oem", StringComparison.Ordinal))
        {
            uint ch = MapVirtualKey((uint)KeyInterop.VirtualKeyFromKey(key), MAPVK_VK_TO_CHAR) & 0x7FFFFFFF;
            if (ch is > 32 and < 0xFFFF)
                return char.ToUpper((char)ch, System.Globalization.CultureInfo.CurrentCulture).ToString();
        }
        return key.ToString();
    }
}

/// <summary>
/// RegisterHotKey ile sistem genelinde kısayol. Yalnızca mesaj alan gizli bir pencereye bağlıdır;
/// basıldığında Windows bize ön plana geçme hakkı da verir (Peek kutuları etkinleştirebilir).
/// </summary>
internal sealed class GlobalHotKey : IDisposable
{
    private const int HotKeyId = 0x4446; // "DF"
    private static readonly IntPtr HWND_MESSAGE = new(-3);

    private readonly HwndSource _window;
    private bool _registered;

    public GlobalHotKey()
    {
        _window = new HwndSource(new HwndSourceParameters("DeskFence.HotKey")
        {
            ParentWindow = HWND_MESSAGE,
            WindowStyle = 0,
        });
        _window.AddHook(WndProc);
    }

    public event EventHandler? Pressed;

    /// <summary>Kayıtlı kısayol (yoksa null).</summary>
    public HotKeyGesture? Current { get; private set; }

    /// <summary>Kısayolu değiştirir. Başka bir uygulama kullanıyorsa false (önceki kayıt kaldırılmış olur).</summary>
    public bool Register(HotKeyGesture? gesture)
    {
        Unregister();
        if (gesture is not HotKeyGesture g) return true;

        _registered = RegisterHotKey(_window.Handle, HotKeyId, g.Modifiers | MOD_NOREPEAT, g.VirtualKey);
        Current = _registered ? g : null;
        return _registered;
    }

    private void Unregister()
    {
        if (_registered)
            UnregisterHotKey(_window.Handle, HotKeyId);
        _registered = false;
        Current = null;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && wParam.ToInt32() == HotKeyId)
        {
            Pressed?.Invoke(this, EventArgs.Empty);
            handled = true;
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        Unregister();
        _window.RemoveHook(WndProc);
        _window.Dispose();
    }
}

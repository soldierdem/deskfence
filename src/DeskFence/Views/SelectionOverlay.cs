using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using DeskFence.Native;

namespace DeskFence.Views;

/// <summary>
/// Masaüstünde sağ tık (veya Alt + sol tık) ile sürüklerken çizilen yarı saydam seçim çerçevesi.
/// Fareyi hiç yakalamaz (WS_EX_TRANSPARENT), etkinleşmez, görev çubuğunda görünmez.
/// Konum ve boyut doğrudan fiziksel piksel olarak verilir.
/// </summary>
internal sealed class SelectionOverlay : Window
{
    private const long WS_EX_TRANSPARENT = 0x00000020;
    private const long WS_EX_NOACTIVATE = 0x08000000;
    private const long WS_EX_LAYERED = 0x00080000;

    private static readonly Brush ValidFill = Freeze(new SolidColorBrush(Color.FromArgb(0x38, 0x60, 0xA5, 0xFA)));
    private static readonly Brush ValidStroke = Freeze(new SolidColorBrush(Color.FromArgb(0xE6, 0x60, 0xA5, 0xFA)));
    private static readonly Brush InvalidFill = Freeze(new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush InvalidStroke = Freeze(new SolidColorBrush(Color.FromArgb(0xAA, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush MarqueeFill = Freeze(new SolidColorBrush(Color.FromArgb(0x42, 0x00, 0x78, 0xD7)));
    private static readonly Brush MarqueeStroke = Freeze(new SolidColorBrush(Color.FromArgb(0xE6, 0x00, 0x78, 0xD7)));
    private static readonly DoubleCollection Dashes = Freeze(new DoubleCollection { 4, 3 });

    private readonly Rectangle _frame;
    private readonly TextBlock _label;
    private IntPtr _hwnd;
    private bool _menuMode;

    public SelectionOverlay()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Focusable = false;
        SizeToContent = SizeToContent.Manual;
        Left = -32000;
        Top = -32000;
        Width = 1;
        Height = 1;
        Title = "DeskFence seçim";

        _frame = new Rectangle
        {
            RadiusX = 6,
            RadiusY = 6,
            StrokeThickness = 1.5,
            SnapsToDevicePixels = true,
        };
        _label = new TextBlock
        {
            Foreground = Brushes.White,
            FontSize = 12,
            FontFamily = new FontFamily("Segoe UI"),
        };
        var labelHost = new Border
        {
            Background = Freeze(new SolidColorBrush(Color.FromArgb(0xB0, 0x10, 0x14, 0x1C))),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(6, 2, 6, 3),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = _label,
        };

        var root = new Grid { IsHitTestVisible = false };
        root.Children.Add(_frame);
        root.Children.Add(labelHost);
        Content = root;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        ApplyPassiveStyles();
    }

    /// <summary>Çerçeveyi verilen fiziksel dikdörtgende gösterir; geçersizse (çok küçük) kesik çizgili gri çizer.</summary>
    public void ShowRect(NativeMethods.RECT r, bool valid, string label)
    {
        _frame.RadiusX = 6;
        _frame.RadiusY = 6;
        _frame.StrokeThickness = 1.5;
        _frame.Fill = valid ? ValidFill : InvalidFill;
        _frame.Stroke = valid ? ValidStroke : InvalidStroke;
        _frame.StrokeDashArray = valid ? null : Dashes;
        _label.Text = label;
        _label.Parent.SetValue(VisibilityProperty, r.Width >= 70 && r.Height >= 30 ? Visibility.Visible : Visibility.Collapsed);

        ShowBounds(r);
    }

    /// <summary>Klasik Windows masaüstü mavi seçim karesini (keskin köşe, etiketsiz) gösterir.</summary>
    public void ShowMarquee(NativeMethods.RECT r)
    {
        _frame.RadiusX = 0;
        _frame.RadiusY = 0;
        _frame.StrokeThickness = 1;
        _frame.Fill = MarqueeFill;
        _frame.Stroke = MarqueeStroke;
        _frame.StrokeDashArray = null;
        _label.Parent.SetValue(VisibilityProperty, Visibility.Collapsed);

        ShowBounds(r);
    }

    private void ShowBounds(NativeMethods.RECT r)
    {
        if (!IsVisible)
            Show();
        if (_hwnd == IntPtr.Zero) return;

        NativeMethods.SetWindowPos(_hwnd, NativeMethods.HWND_TOPMOST, r.Left, r.Top,
            Math.Max(1, r.Width), Math.Max(1, r.Height),
            NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW | NativeMethods.SWP_NOOWNERZORDER);
    }

    /// <summary>
    /// Menü açılmadan önce: pencereyi etkinleşebilir yapıp ön plana alır. Böylece menü klavyeyle kullanılabilir
    /// ve dışına tıklanınca kapanır.
    /// </summary>
    public void PrepareForMenu()
    {
        if (_hwnd == IntPtr.Zero) return;
        _menuMode = true;
        long ex = NativeMethods.GetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        ex &= ~(WS_EX_TRANSPARENT | WS_EX_NOACTIVATE);
        NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(ex));
        InputNativeMethods.ForceForeground(_hwnd);
    }

    public void HideOverlay()
    {
        if (_menuMode)
        {
            _menuMode = false;
            ApplyPassiveStyles();
        }
        if (IsVisible)
            Hide();
    }

    private void ApplyPassiveStyles()
    {
        if (_hwnd == IntPtr.Zero) return;
        long ex = NativeMethods.GetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        ex |= NativeMethods.WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_LAYERED;
        ex &= ~NativeMethods.WS_EX_APPWINDOW;
        NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(ex));
    }

    private static T Freeze<T>(T f) where T : Freezable
    {
        f.Freeze();
        return f;
    }
}

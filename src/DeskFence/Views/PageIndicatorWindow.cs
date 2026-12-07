using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using DeskFence.Native;

namespace DeskFence.Views;

/// <summary>
/// Masaüstü sayfası değiştiğinde ekranın alt ortasında 1,5 saniye görünüp kaybolan
/// minimal sayfa göstergesi (● ○ ○ + sayfa adı). Fareyi yakalamaz, etkinleşmez.
/// </summary>
internal sealed class PageIndicatorWindow : Window
{
    private const long WS_EX_TRANSPARENT = 0x00000020;
    private const long WS_EX_NOACTIVATE = 0x08000000;
    private const long WS_EX_LAYERED = 0x00080000;

    private static readonly Duration FadeInDuration = TimeSpan.FromMilliseconds(140);
    private static readonly Duration FadeOutDuration = TimeSpan.FromMilliseconds(260);
    private static readonly TimeSpan VisibleDuration = TimeSpan.FromMilliseconds(1500);

    private static readonly Brush ActiveDotBrush = Freeze(new SolidColorBrush(Colors.White));
    private static readonly Brush InactiveDotBrush = Freeze(new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF)));

    private readonly StackPanel _dotsPanel;
    private readonly TextBlock _nameText;
    private readonly DispatcherTimer _hideTimer;
    private IntPtr _hwnd;
    private bool _hiding;

    public PageIndicatorWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Focusable = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        Opacity = 0;
        Title = "DeskFence sayfa göstergesi";

        _dotsPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };

        _nameText = new TextBlock
        {
            Foreground = Freeze(new SolidColorBrush(Color.FromArgb(0xE6, 0xFF, 0xFF, 0xFF))),
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };

        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
        };
        row.Children.Add(_dotsPanel);
        row.Children.Add(_nameText);

        var pill = new Border
        {
            Background = Freeze(new SolidColorBrush(Color.FromArgb(0xCC, 0x14, 0x14, 0x18))),
            BorderBrush = Freeze(new SolidColorBrush(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF))),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(14, 7, 14, 7),
            IsHitTestVisible = false,
            Child = row,
        };

        Content = pill;

        _hideTimer = new DispatcherTimer { Interval = VisibleDuration };
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            FadeOut();
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        long ex = NativeMethods.GetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        ex |= NativeMethods.WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_LAYERED;
        ex &= ~NativeMethods.WS_EX_APPWINDOW;
        NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(ex));
    }

    /// <summary>Geçerli sayfayı ekranın alt ortasında 1,5 saniye gösterir.</summary>
    public void ShowPage(int activeIndex, int pageCount, string pageName)
    {
        _dotsPanel.Children.Clear();
        for (int i = 0; i < pageCount; i++)
        {
            bool active = i == activeIndex;
            _dotsPanel.Children.Add(new Ellipse
            {
                Width = active ? 8 : 6,
                Height = active ? 8 : 6,
                Fill = active ? ActiveDotBrush : InactiveDotBrush,
                Margin = new Thickness(i == 0 ? 0 : 6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
            });
        }
        _nameText.Text = pageName;

        _hiding = false;
        _hideTimer.Stop();

        if (!IsVisible)
        {
            Opacity = 0;
            Show();
        }
        UpdateLayout();
        PositionBottomCenter();

        var anim = new DoubleAnimation(1, FadeInDuration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop,
        };
        Opacity = 1;
        BeginAnimation(OpacityProperty, anim, HandoffBehavior.SnapshotAndReplace);

        _hideTimer.Start();
    }

    private void PositionBottomCenter()
    {
        Rect work = SystemParameters.WorkArea;
        Left = work.Left + (work.Width - ActualWidth) / 2;
        Top = work.Bottom - ActualHeight - 24;
    }

    private void FadeOut()
    {
        if (_hiding || !IsVisible) return;
        _hiding = true;

        var anim = new DoubleAnimation(0, FadeOutDuration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn },
            FillBehavior = FillBehavior.HoldEnd,
        };
        anim.Completed += (_, _) =>
        {
            if (_hiding) Hide();
        };
        BeginAnimation(OpacityProperty, anim, HandoffBehavior.SnapshotAndReplace);
    }

    private static T Freeze<T>(T f) where T : Freezable
    {
        f.Freeze();
        return f;
    }
}

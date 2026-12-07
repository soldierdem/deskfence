using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace DeskFence.Views;

/// <summary>Sürükleme sırasında simgenin nereye bırakılacağını gösteren dikey çizgi.</summary>
internal sealed class InsertionAdorner : Adorner
{
    private static readonly Brush LineBrush = CreateBrush();

    public InsertionAdorner(UIElement adornedElement, bool after)
        : base(adornedElement)
    {
        After = after;
        IsHitTestVisible = false;
    }

    /// <summary>true: öğenin sağına, false: soluna.</summary>
    public bool After { get; }

    protected override void OnRender(DrawingContext dc)
    {
        Size size = AdornedElement.RenderSize;
        const double width = 3;
        // Öğeler arasındaki boşluğun (2+2 px kenar boşluğu) ortasına çiz.
        double x = After ? size.Width + 2 - width / 2 : -2 - width / 2;
        dc.DrawRoundedRectangle(LineBrush, null, new Rect(x, 4, width, Math.Max(0, size.Height - 8)), 1.5, 1.5);
    }

    private static Brush CreateBrush()
    {
        var brush = new SolidColorBrush(Color.FromArgb(0xE6, 0x60, 0xCD, 0xFF));
        brush.Freeze();
        return brush;
    }
}

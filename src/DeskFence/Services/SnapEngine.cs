namespace DeskFence.Services;

/// <summary>Ekran pikseli cinsinden dikdörtgen (sol, üst, sağ, alt; sağ/alt hariç).</summary>
public readonly record struct SnapRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;
}

/// <summary>Bir taşıma/boyutlandırma boyunca sabit kalan yapışma hedefleri (fiziksel piksel).</summary>
internal sealed record SnapContext(IReadOnlyList<SnapRect> WorkAreas, IReadOnlyList<SnapRect> Others, int Tolerance, int Gap);

/// <summary>Boyutlandırmada sürüklenen kenarlar.</summary>
[Flags]
public enum SnapEdges
{
    None = 0,
    Left = 1,
    Top = 2,
    Right = 4,
    Bottom = 8,
    All = Left | Top | Right | Bottom,
}

/// <summary>
/// Manyetik hizalama: taşınan/boyutlandırılan kutunun kenarlarını tolerans içindeki en yakın
/// ekran çalışma alanı kenarına veya başka bir kutunun kenarına çeker. Saf hesaplama; pencereye dokunmaz.
/// <para>
/// Diğer kutular için: yan yana yapışma (benim solum ↔ onun sağı) ve hizalama (benim solum ↔ onun solu).
/// Bir kutunun dikey kenarları yalnızca o kutuyla dikeyde örtüşüyorsak (veya tolerans kadar yakınsak)
/// hedef olur; böylece ekranın öbür ucundaki bir kutuya "uzaktan" yapışılmaz.
/// </para>
/// </summary>
public static class SnapEngine
{
    /// <summary>Boyutlandırmada kutunun inebileceği en küçük kenar uzunluğu (piksel).</summary>
    public const int MinSize = 40;

    /// <summary>Yan yana / alt alta hizalanan iki kutu arasındaki otomatik düzenli boşluk (DIP).</summary>
    public const int DefaultFenceGapDip = 10;

    /// <param name="rect">Önerilen dikdörtgen (WM_MOVING / WM_SIZING).</param>
    /// <param name="moving">true: taşıma (iki kenar birlikte kayar); false: boyutlandırma.</param>
    /// <param name="edges">Boyutlandırmada sürüklenen kenarlar (taşımada yok sayılır).</param>
    /// <param name="workAreas">Monitör çalışma alanları (görev çubuğu hariç).</param>
    /// <param name="others">Diğer kutuların dikdörtgenleri.</param>
    /// <param name="tolerance">Yapışma mesafesi (piksel).</param>
    /// <param name="gap">Komşu kutular arasındaki otomatik boşluk (piksel).</param>
    public static SnapRect Snap(SnapRect rect, bool moving, SnapEdges edges,
        IReadOnlyList<SnapRect> workAreas, IReadOnlyList<SnapRect> others, int tolerance, int gap = 0)
    {
        if (tolerance <= 0) return rect;
        if (moving) edges = SnapEdges.All;
        gap = Math.Max(0, gap);
        int overlapMargin = tolerance + gap;

        // --- Yatay eksen (sol/sağ kenarlar) ---
        var xLines = new List<(int Value, bool ForLeft, bool ForRight)>();
        foreach (SnapRect a in workAreas)
        {
            xLines.Add((a.Left + gap, true, false));
            xLines.Add((a.Right - gap, false, true));
        }
        foreach (SnapRect o in others)
        {
            if (!Overlaps(rect.Top, rect.Bottom, o.Top, o.Bottom, overlapMargin)) continue;
            xLines.Add((o.Right + gap, true, false)); // Sağına düzenli boşlukla yapış
            xLines.Add((o.Left - gap, false, true));  // Soluna düzenli boşlukla yapış
            xLines.Add((o.Left, true, false));        // Sol kenarları aynı hizaya getir
            xLines.Add((o.Right, false, true));       // Sağ kenarları aynı hizaya getir
        }

        int? dLeft = edges.HasFlag(SnapEdges.Left) ? Best(rect.Left, xLines.Where(l => l.ForLeft).Select(l => l.Value), tolerance) : null;
        int? dRight = edges.HasFlag(SnapEdges.Right) ? Best(rect.Right, xLines.Where(l => l.ForRight).Select(l => l.Value), tolerance) : null;

        int left = rect.Left, right = rect.Right;
        if (moving)
        {
            int? d = Closest(dLeft, dRight);
            if (d is int dx) { left += dx; right += dx; }
        }
        else
        {
            if (dLeft is int dl && right - (left + dl) >= MinSize) left += dl;
            if (dRight is int dr && (right + dr) - left >= MinSize) right += dr;
        }

        // --- Dikey eksen (üst/alt kenarlar); yatay sonuç kullanılır ---
        var yLines = new List<(int Value, bool ForTop, bool ForBottom)>();
        foreach (SnapRect a in workAreas)
        {
            yLines.Add((a.Top + gap, true, false));
            yLines.Add((a.Bottom - gap, false, true));
        }
        foreach (SnapRect o in others)
        {
            if (!Overlaps(left, right, o.Left, o.Right, overlapMargin)) continue;
            yLines.Add((o.Bottom + gap, true, false)); // Altına düzenli boşlukla yapış
            yLines.Add((o.Top - gap, false, true));    // Üstüne düzenli boşlukla yapış
            yLines.Add((o.Top, true, false));          // Üst kenarları aynı hizaya getir
            yLines.Add((o.Bottom, false, true));       // Alt kenarları aynı hizaya getir
        }

        int? dTop = edges.HasFlag(SnapEdges.Top) ? Best(rect.Top, yLines.Where(l => l.ForTop).Select(l => l.Value), tolerance) : null;
        int? dBottom = edges.HasFlag(SnapEdges.Bottom) ? Best(rect.Bottom, yLines.Where(l => l.ForBottom).Select(l => l.Value), tolerance) : null;

        int top = rect.Top, bottom = rect.Bottom;
        if (moving)
        {
            int? d = Closest(dTop, dBottom);
            if (d is int dy) { top += dy; bottom += dy; }
        }
        else
        {
            if (dTop is int dt && bottom - (top + dt) >= MinSize) top += dt;
            if (dBottom is int db && (bottom + db) - top >= MinSize) bottom += db;
        }

        return new SnapRect(left, top, right, bottom);
    }

    /// <summary>WM_SIZING'in wParam değerini (WMSZ_*) kenarlara çevirir.</summary>
    public static SnapEdges EdgesFromSizingCode(int wmsz) => wmsz switch
    {
        1 => SnapEdges.Left,
        2 => SnapEdges.Right,
        3 => SnapEdges.Top,
        4 => SnapEdges.Top | SnapEdges.Left,
        5 => SnapEdges.Top | SnapEdges.Right,
        6 => SnapEdges.Bottom,
        7 => SnapEdges.Bottom | SnapEdges.Left,
        8 => SnapEdges.Bottom | SnapEdges.Right,
        _ => SnapEdges.None,
    };

    /// <summary>[a1,a2) ile [b1,b2) aralıkları örtüşüyor ya da tolerans kadar yakın mı?</summary>
    private static bool Overlaps(int a1, int a2, int b1, int b2, int tolerance) =>
        a1 < b2 + tolerance && b1 < a2 + tolerance;

    /// <summary>Değeri tolerans içindeki en yakın çizgiye taşıyacak fark (yoksa null).</summary>
    private static int? Best(int value, IEnumerable<int> lines, int tolerance)
    {
        int? best = null;
        foreach (int line in lines)
        {
            int d = line - value;
            if (Math.Abs(d) <= tolerance && (best is null || Math.Abs(d) < Math.Abs(best.Value)))
                best = d;
        }
        return best;
    }

    private static int? Closest(int? a, int? b) =>
        a is null ? b : b is null ? a : Math.Abs(a.Value) <= Math.Abs(b.Value) ? a : b;
}

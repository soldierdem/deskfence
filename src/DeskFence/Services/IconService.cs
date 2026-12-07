using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using DeskFence.Native;
using static DeskFence.Native.ShellNativeMethods;

namespace DeskFence.Services;

/// <summary>
/// Gerçek Windows ikonlarını 48x48 (SHIL_EXTRALARGE) sistem görüntü listesinden alır.
/// <para>
/// Önbellek anahtarı, sistem görüntü listesi indeksi + kaplama (ör. kısayol oku) değeridir:
/// aynı ikonu paylaşan tüm dosyalar (ör. tüm .txt'ler, tüm klasörler) tek bir BitmapSource kullanır.
/// Alınan her HICON, WPF bitmap'ine kopyalandıktan hemen sonra DestroyIcon ile serbest bırakılır.
/// </para>
/// </summary>
internal sealed class IconService
{
    private readonly ShellWorker _shell;
    private readonly ConcurrentDictionary<int, BitmapSource> _cache = new();
    private IImageList? _imageList; // Yalnızca shell iş parçacığında kullanılır.

    public IconService(ShellWorker shell)
    {
        _shell = shell;
    }

    /// <summary>Önbellekteki farklı ikon sayısı (tanılama için).</summary>
    public int CachedIconCount => _cache.Count;

    /// <summary>Dosya/klasör/kısayol ikonunu arka planda yükler. Başarısızsa null.</summary>
    public Task<BitmapSource?> GetIconAsync(string path) => _shell.InvokeAsync(() => Load(path));

    private BitmapSource? Load(string path)
    {
        var info = new SHFILEINFO();
        IntPtr result = SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(),
            SHGFI_SYSICONINDEX | SHGFI_ICON | SHGFI_OVERLAYINDEX | SHGFI_LARGEICON);

        // SHGFI_OVERLAYINDEX, SHGFI_ICON gerektirir; o ikonu kullanmıyoruz ama serbest bırakmak zorundayız.
        if (info.hIcon != IntPtr.Zero)
            DestroyIcon(info.hIcon);

        if (result == IntPtr.Zero)
            return null;

        int key = info.iIcon; // Alt 24 bit: görüntü indeksi, üst 8 bit: kaplama indeksi.
        if (_cache.TryGetValue(key, out BitmapSource? cached))
            return cached;

        IImageList? list = GetImageList();
        if (list is null)
            return null;

        int index = key & 0x00FFFFFF;
        int overlay = (key >> 24) & 0xFF;
        int flags = ILD_TRANSPARENT | (overlay << 8); // INDEXTOOVERLAYMASK(overlay)

        IntPtr hIcon = IntPtr.Zero;
        try
        {
            if (list.GetIcon(index, flags, out hIcon) != 0 || hIcon == IntPtr.Zero)
                return null;

            BitmapSource bitmap = Imaging.CreateBitmapSourceFromHIcon(
                hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            bitmap.Freeze(); // UI iş parçacığına güvenle aktarılabilsin.

            return _cache.GetOrAdd(key, bitmap);
        }
        finally
        {
            if (hIcon != IntPtr.Zero)
                DestroyIcon(hIcon);
        }
    }

    private IImageList? GetImageList()
    {
        if (_imageList is not null)
            return _imageList;

        Guid iid = IID_IImageList;
        // Sistem görüntü listesi shell'e aittir; serbest bırakılmaz/yok edilmez.
        if (SHGetImageList(SHIL_EXTRALARGE, ref iid, out IImageList list) == 0)
            _imageList = list;
        else
            Logger.Error("SHGetImageList(SHIL_EXTRALARGE) başarısız.");

        return _imageList;
    }
}

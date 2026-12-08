using System.Collections.Concurrent;
using System.IO;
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
    private const int ThumbnailSizePx = 96;
    private const int MaxThumbnailCache = 256;

    /// <summary>Önizleme (küçük resim) gösterilecek görsel / video / medya uzantıları.</summary>
    private static readonly HashSet<string> ThumbnailExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp", ".tif", ".tiff", ".jfif", ".heic", ".heif", ".avif",
        ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".webm", ".m4v", ".svg", ".psd", ".pdf",
    };

    /// <summary>Shell önbelleği kapalı/hazır değilse WPF ile doğrudan çözülebilen görsel uzantıları.</summary>
    private static readonly HashSet<string> DirectImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp", ".tif", ".tiff", ".jfif",
    };

    private readonly ShellWorker _shell;
    private readonly ConcurrentDictionary<int, BitmapSource> _cache = new();
    private readonly ConcurrentDictionary<(string Path, long Ticks), BitmapSource> _thumbnailCache = new();
    private IImageList? _imageList; // Yalnızca shell iş parçacığında kullanılır.

    public IconService(ShellWorker shell)
    {
        _shell = shell;
    }

    /// <summary>Önbellekteki farklı ikon sayısı (tanılama için).</summary>
    public int CachedIconCount => _cache.Count + _thumbnailCache.Count;

    /// <summary>Dosya/klasör/kısayol ikonunu (ve görsellerde önizlemesini) arka planda yükler. Başarısızsa null.</summary>
    public Task<BitmapSource?> GetIconAsync(string path) => _shell.InvokeAsync(() => Load(path));

    private BitmapSource? Load(string path)
    {
        if (DesktopService.IsVirtualShellPath(path))
            return LoadVirtualShellIcon(path);

        string ext = Path.GetExtension(path);
        if (ext.Length > 0 && ThumbnailExtensions.Contains(ext) && File.Exists(path))
        {
            if (TryGetThumbnail(path, ext) is BitmapSource thumb)
                return thumb;
        }

        var info = new SHFILEINFO();
        IntPtr result = SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(),
            SHGFI_SYSICONINDEX | SHGFI_ICON | SHGFI_OVERLAYINDEX | SHGFI_LARGEICON);

        // SHGFI_OVERLAYINDEX, SHGFI_ICON gerektirir; o ikonu kullanmıyoruz ama serbest bırakmak zorundayız.
        if (info.hIcon != IntPtr.Zero)
            DestroyIcon(info.hIcon);

        if (result == IntPtr.Zero)
            return null;

        return LoadFromImageListKey(info.iIcon);
    }

    private BitmapSource? LoadVirtualShellIcon(string shellPath)
    {
        IntPtr pidl = IntPtr.Zero;
        try
        {
            if (SHParseDisplayName(shellPath, IntPtr.Zero, out pidl, 0, out _) != 0 || pidl == IntPtr.Zero)
                return null;

            var info = new SHFILEINFO();
            IntPtr result = SHGetFileInfo(pidl, 0, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(),
                SHGFI_PIDL | SHGFI_SYSICONINDEX | SHGFI_ICON | SHGFI_OVERLAYINDEX | SHGFI_LARGEICON);
            if (info.hIcon != IntPtr.Zero)
                DestroyIcon(info.hIcon);
            if (result == IntPtr.Zero)
                return null;

            return LoadFromImageListKey(info.iIcon);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (pidl != IntPtr.Zero)
                ILFree(pidl);
        }
    }

    private BitmapSource? LoadFromImageListKey(int key)
    {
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

    private BitmapSource? TryGetThumbnail(string path, string ext)
    {
        long ticks;
        try
        {
            ticks = File.GetLastWriteTimeUtc(path).Ticks;
        }
        catch (IOException)
        {
            return null;
        }

        var key = (path.ToLowerInvariant(), ticks);
        if (_thumbnailCache.TryGetValue(key, out BitmapSource? cached))
            return cached;

        BitmapSource? bitmap = TryLoadShellThumbnail(path)
            ?? (DirectImageExtensions.Contains(ext) ? TryLoadDirectImageThumbnail(path) : null);

        if (bitmap is null)
            return null;

        if (_thumbnailCache.Count >= MaxThumbnailCache)
            _thumbnailCache.Clear();

        return _thumbnailCache.GetOrAdd(key, bitmap);
    }

    /// <summary>Windows Kabuğu (IShellItemImageFactory) ile yerel küçük resim alır (PNG/JPG/HEIC/MP4/PDF vb.).</summary>
    private static BitmapSource? TryLoadShellThumbnail(string path)
    {
        IShellItemImageFactory? factory = null;
        IntPtr hBitmap = IntPtr.Zero;
        try
        {
            Guid iid = IID_IShellItemImageFactory;
            if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out factory) != 0 || factory is null)
                return null;

            int hr = factory.GetImage(new SIZE(ThumbnailSizePx, ThumbnailSizePx),
                SIIGBF_THUMBNAILONLY | SIIGBF_BIGGERSIZEOK, out hBitmap);
            if (hr != 0 || hBitmap == IntPtr.Zero)
                return null;

            BitmapSource src = Imaging.CreateBitmapSourceFromHBitmap(
                hBitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();
            return src;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (hBitmap != IntPtr.Zero)
                DeleteObject(hBitmap);
            if (factory is not null)
                Marshal.ReleaseComObject(factory);
        }
    }

    /// <summary>
    /// Shell küçük resim veremediğinde standart görselleri dosyayı kilitlemeden bellek üzerinden çözer.
    /// </summary>
    private static BitmapSource? TryLoadDirectImageThumbnail(string path)
    {
        try
        {
            var fi = new FileInfo(path);
            if (!fi.Exists || fi.Length == 0 || fi.Length > 40 * 1024 * 1024)
                return null;

            byte[] bytes;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                bytes = new byte[fs.Length];
                fs.ReadExactly(bytes);
            }

            using var ms = new MemoryStream(bytes);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.StreamSource = ms;
            bmp.DecodePixelWidth = ThumbnailSizePx;
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }
}

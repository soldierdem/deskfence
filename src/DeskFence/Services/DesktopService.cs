using System.IO;
using System.Runtime.InteropServices;
using DeskFence.Models;
using DeskFence.Native;
using Microsoft.Win32;
using static DeskFence.Native.ShellNativeMethods;

namespace DeskFence.Services;

/// <summary>
/// Kullanıcı ve ortak masaüstü klasörlerini tarar, görünen adları shell'den alır ve
/// FileSystemWatcher ile değişiklikleri (kısa bir debounce sonrası) <see cref="Changed"/> olarak bildirir.
/// </summary>
internal sealed class DesktopService : IDisposable
{
    private static readonly TimeSpan DebounceDelay = TimeSpan.FromMilliseconds(250);

    private static readonly HashSet<string> IgnoredNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "desktop.ini", "thumbs.db", "~$desktop.ini",
    };

    private readonly ShellWorker _shell;
    private readonly List<(string Path, bool IsCommon)> _folders = new();
    private readonly List<FileSystemWatcher> _watchers = new();
    private readonly Timer _debounce;
    private bool _disposed;

    public DesktopService(ShellWorker shell)
    {
        _shell = shell;
        _debounce = new Timer(_ => _ = RefreshAsync(), null, Timeout.Infinite, Timeout.Infinite);

        // DesktopDirectory, OneDrive vb. klasör yönlendirmelerini de hesaba katar (%USERPROFILE%\Desktop olmayabilir).
        AddFolder(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), isCommon: false);
        AddFolder(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), isCommon: true);
    }

    /// <summary>Taranan masaüstü klasörleri.</summary>
    public IReadOnlyList<string> Folders => _folders.Select(f => f.Path).ToList();

    /// <summary>Kullanıcının kendi masaüstü klasörü (dışarıdan bırakılan dosyalar buraya alınır).</summary>
    public string UserDesktopFolder => _folders.Count > 0 ? _folders[0].Path : string.Empty;

    public const string VirtualPrefix = "shell:::";
    public const string RecycleBinPath = "shell:::{645FF040-5081-101B-9F08-00AA002F954E}";

    private static readonly (string Clsid, string FallbackName, bool DefaultVisible)[] SystemDesktopIcons =
    {
        ("{20D04FE0-3AEA-1069-A2D8-08002B30309D}", "Bu Bilgisayar", false),
        ("{645FF040-5081-101B-9F08-00AA002F954E}", "Geri Dönüşüm Kutusu", true),
        ("{5399E694-6CE5-4D6C-8FCE-1D8870FDCBA0}", "Denetim Masası", false),
        ("{59031a47-3f72-44a7-89c5-5595fe6b30ee}", "Kullanıcı Dosyaları", false),
        ("{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}", "Ağ", false),
    };

    /// <summary>Sanal Windows sistem simgesi mi (Geri Dönüşüm Kutusu, Bu Bilgisayar, Denetim Masası vb.)?</summary>
    public static bool IsVirtualShellPath(string path) =>
        path.StartsWith(VirtualPrefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>Yol doğrudan bir masaüstü klasörünün içinde mi veya sanal masaüstü sistem simgesi mi?</summary>
    public bool IsDirectlyOnDesktop(string path)
    {
        if (IsVirtualShellPath(path)) return true;
        string? parent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(path));
        return parent is not null
            && _folders.Any(f => string.Equals(Path.TrimEndingDirectorySeparator(f.Path), parent, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Bir öğe yeniden adlandırıldığında (eski yol, yeni yol) hemen tetiklenir; böylece öğe
    /// bulunduğu kutuda kalır. Arka plan iş parçacığında tetiklenir.
    /// </summary>
    public event EventHandler<(string OldPath, string NewPath)>? ItemRenamed;

    /// <summary>
    /// Masaüstü içeriği değiştiğinde (sıralı tam liste ile) tetiklenir.
    /// UI iş parçacığında DEĞİL, arka planda tetiklenir; dinleyici Dispatcher'a aktarmalıdır.
    /// </summary>
    public event EventHandler<IReadOnlyList<DesktopItem>>? Changed;

    /// <summary>Masaüstünü shell iş parçacığında tarar.</summary>
    public Task<IReadOnlyList<DesktopItem>> ScanAsync() => _shell.InvokeAsync(Scan);

    /// <summary>Tarar ve sonucu <see cref="Changed"/> ile yayınlar.</summary>
    public async Task RefreshAsync()
    {
        if (_disposed) return;
        try
        {
            IReadOnlyList<DesktopItem> items = await ScanAsync().ConfigureAwait(false);
            if (!_disposed)
                Changed?.Invoke(this, items);
        }
        catch (TaskCanceledException)
        {
            // Kapatılıyor.
        }
        catch (Exception ex)
        {
            Logger.Error("Masaüstü taranamadı.", ex);
        }
    }

    public void StartWatching()
    {
        foreach ((string path, _) in _folders)
        {
            try
            {
                var watcher = new FileSystemWatcher(path)
                {
                    IncludeSubdirectories = false,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName
                                 | NotifyFilters.Attributes | NotifyFilters.LastWrite,
                    InternalBufferSize = 64 * 1024,
                };
                watcher.Created += OnFileSystemEvent;
                watcher.Deleted += OnFileSystemEvent;
                watcher.Renamed += OnRenamed;
                watcher.Changed += OnFileSystemEvent;
                watcher.Error += OnWatcherError;
                watcher.EnableRaisingEvents = true;
                _watchers.Add(watcher);
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
            {
                Logger.Error($"Klasör izlenemiyor: {path}", ex);
            }
        }
    }

    // ------------------------------------------------------------------ İzleme

    private void OnFileSystemEvent(object sender, FileSystemEventArgs e) => ScheduleRefresh();

    private void OnRenamed(object sender, RenamedEventArgs e)
    {
        if (!_disposed)
            ItemRenamed?.Invoke(this, (e.OldFullPath, e.FullPath));
        ScheduleRefresh();
    }

    private void OnWatcherError(object sender, ErrorEventArgs e)
    {
        // Genelde tampon taşması: olay kaçmış olabilir, tam tarama yeterli.
        Logger.Error("FileSystemWatcher hatası; yeniden taranıyor.", e.GetException());
        if (sender is FileSystemWatcher w && !_disposed)
        {
            try
            {
                w.EnableRaisingEvents = false;
                w.EnableRaisingEvents = true;
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
            {
                Logger.Error("FileSystemWatcher yeniden başlatılamadı.", ex);
            }
        }
        ScheduleRefresh();
    }

    /// <summary>Art arda gelen olayları (ör. kopyalama sırasında onlarca Changed) tek taramada birleştirir.</summary>
    private void ScheduleRefresh()
    {
        if (!_disposed)
            _debounce.Change(DebounceDelay, Timeout.InfiniteTimeSpan);
    }

    // ------------------------------------------------------------------ Tarama (shell iş parçacığında)

    private IReadOnlyList<DesktopItem> Scan()
    {
        bool showHidden = ExplorerShowsHiddenFiles();
        var items = new List<DesktopItem>();

        foreach ((string folder, bool isCommon) in _folders)
        {
            try
            {
                if (Directory.Exists(folder))
                    items.AddRange(ScanFolder(folder, isCommon, showHidden));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Logger.Error($"Klasör okunamadı: {folder}", ex);
            }
        }

        items.AddRange(ScanSystemDesktopIcons());
        items.Sort(CompareItems);
        return items;
    }

    /// <summary>
    /// Windows "Masaüstü simge ayarları"nda açık olan sistem simgelerini (Geri Dönüşüm Kutusu,
    /// Bu Bilgisayar, Denetim Masası, Ağ, Kullanıcı Dosyaları) tarar.
    /// </summary>
    private static List<DesktopItem> ScanSystemDesktopIcons()
    {
        var list = new List<DesktopItem>();
        foreach ((string clsid, string fallbackName, bool defaultVisible) in SystemDesktopIcons)
        {
            if (!IsSystemDesktopIconVisible(clsid, defaultVisible))
                continue;

            string shellPath = VirtualPrefix + clsid;
            string displayName = GetVirtualDisplayName(shellPath, fallbackName);
            DateTime stamp = DateTime.MinValue;
            if (string.Equals(shellPath, RecycleBinPath, StringComparison.OrdinalIgnoreCase))
            {
                // Geri Dönüşüm Kutusu boş/dolu geçişinde ikonu otomatik tazelensin.
                stamp = new DateTime(IsRecycleBinEmpty() ? 1 : 2, DateTimeKind.Utc);
            }
            list.Add(new DesktopItem(shellPath, displayName, IsFolder: false, IsShortcut: false, IsCommon: false, stamp));
        }
        return list;
    }

    private static bool IsSystemDesktopIconVisible(string clsid, bool defaultVisible)
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Explorer\HideDesktopIcons\NewStartPanel")
                ?? Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Explorer\HideDesktopIcons\ClassicStartMenu");
            if (key?.GetValue(clsid) is int hidden)
                return hidden == 0;
            return defaultVisible;
        }
        catch (System.Security.SecurityException)
        {
            return defaultVisible;
        }
    }

    private static string GetVirtualDisplayName(string shellPath, string fallback)
    {
        IntPtr pidl = IntPtr.Zero;
        try
        {
            if (SHParseDisplayName(shellPath, IntPtr.Zero, out pidl, 0, out _) == 0 && pidl != IntPtr.Zero)
            {
                var info = new SHFILEINFO();
                if (SHGetFileInfo(pidl, 0, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(), SHGFI_PIDL | SHGFI_DISPLAYNAME) != IntPtr.Zero
                    && !string.IsNullOrWhiteSpace(info.szDisplayName))
                    return info.szDisplayName;
            }
        }
        catch
        {
        }
        finally
        {
            if (pidl != IntPtr.Zero)
                ILFree(pidl);
        }
        return fallback;
    }

    private static bool IsRecycleBinEmpty()
    {
        try
        {
            var info = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
            return SHQueryRecycleBin(null, ref info) == 0 && info.i64NumItems == 0;
        }
        catch
        {
            return true;
        }
    }

    /// <summary>
    /// Tek bir klasörün doğrudan içeriğini Explorer kurallarıyla (gizli/sistem dosyaları, görünen adlar)
    /// listeler. Shell iş parçacığında (STA) çağrılmalıdır. Klasör okunamazsa IOException /
    /// UnauthorizedAccessException fırlatır.
    /// </summary>
    /// <param name="limit">En fazla bu kadar öğe (çok büyük klasörlerde arayüzü korumak için).</param>
    internal static List<DesktopItem> ScanFolder(string folder, bool isCommon, bool showHidden, int limit = int.MaxValue)
    {
        var items = new List<DesktopItem>();
        IEnumerable<FileSystemInfo> entries = new DirectoryInfo(folder)
            .EnumerateFileSystemInfos("*", new EnumerationOptions
            {
                IgnoreInaccessible = true,
                AttributesToSkip = 0, // Filtreyi aşağıda Explorer kurallarıyla biz uyguluyoruz.
                ReturnSpecialDirectories = false,
            });

        foreach (FileSystemInfo entry in entries)
        {
            if (ShouldSkip(entry, showHidden)) continue;
            if (items.Count >= limit) break;

            bool isFolder = entry is DirectoryInfo;
            bool isShortcut = !isFolder && IsShortcutExtension(entry.Extension);
            items.Add(new DesktopItem(
                entry.FullName,
                GetDisplayName(entry, isShortcut),
                isFolder,
                isShortcut,
                isCommon,
                SafeLastWrite(entry)));
        }
        return items;
    }

    /// <summary>Klasörün shell'deki görünen adı (ör. "Downloads" yerine "İndirilenler").</summary>
    internal static string GetShellDisplayName(string path)
    {
        var info = new SHFILEINFO();
        if (SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(), SHGFI_DISPLAYNAME) != IntPtr.Zero
            && !string.IsNullOrWhiteSpace(info.szDisplayName))
            return info.szDisplayName;

        string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        return name.Length > 0 ? name : path;
    }

    private static bool ShouldSkip(FileSystemInfo entry, bool showHidden)
    {
        if (IgnoredNames.Contains(entry.Name)) return true;

        FileAttributes attr;
        try
        {
            attr = entry.Attributes;
        }
        catch (IOException)
        {
            return true; // Bu arada silinmiş.
        }

        // Korumalı işletim sistemi dosyaları (Gizli + Sistem) her zaman gizli, Explorer varsayılanı gibi.
        if ((attr & (FileAttributes.Hidden | FileAttributes.System)) == (FileAttributes.Hidden | FileAttributes.System))
            return true;

        // Yalnızca gizli dosyalar: Explorer'daki "Gizli öğeleri göster" ayarına uy.
        return (attr & FileAttributes.Hidden) != 0 && !showHidden;
    }

    private static bool IsShortcutExtension(string ext) =>
        ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase) || ext.Equals(".url", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Shell'in görünen adını alır: yerelleştirilmiş klasör adları ve "bilinen uzantıları gizle"
    /// ayarı dahil Explorer ile aynı. Kısayollarda uzantı her durumda gizlenir.
    /// </summary>
    private static string GetDisplayName(FileSystemInfo entry, bool isShortcut)
    {
        var info = new SHFILEINFO();
        string name = SHGetFileInfo(entry.FullName, 0, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(), SHGFI_DISPLAYNAME) != IntPtr.Zero
                      && !string.IsNullOrWhiteSpace(info.szDisplayName)
            ? info.szDisplayName
            : entry.Name;

        if (isShortcut && IsShortcutExtension(Path.GetExtension(name)))
            name = Path.GetFileNameWithoutExtension(name);

        return name;
    }

    private static DateTime SafeLastWrite(FileSystemInfo entry)
    {
        try
        {
            return entry.LastWriteTimeUtc;
        }
        catch (IOException)
        {
            return DateTime.MinValue;
        }
    }

    /// <summary>Önce klasörler, sonra Explorer'ın doğal sıralamasıyla ada göre.</summary>
    public static int CompareByName(DesktopItem a, DesktopItem b) => CompareItems(a, b);

    /// <summary>En yeni önce; eşitlikte ada göre.</summary>
    public static int CompareByDate(DesktopItem a, DesktopItem b)
    {
        int byDate = b.LastWriteUtc.CompareTo(a.LastWriteUtc);
        return byDate != 0 ? byDate : CompareItems(a, b);
    }

    /// <summary>Önce klasörler, sonra uzantıya (kısayollar bir arada), sonra ada göre.</summary>
    public static int CompareByType(DesktopItem a, DesktopItem b)
    {
        if (a.IsFolder != b.IsFolder) return a.IsFolder ? -1 : 1;
        int byExt = StrCmpLogicalW(Path.GetExtension(a.FullPath), Path.GetExtension(b.FullPath));
        return byExt != 0 ? byExt : CompareItems(a, b);
    }

    private static int CompareItems(DesktopItem a, DesktopItem b)
    {
        if (a.IsFolder != b.IsFolder) return a.IsFolder ? -1 : 1;
        int byName = StrCmpLogicalW(a.DisplayName, b.DisplayName);
        return byName != 0 ? byName : string.Compare(a.FullPath, b.FullPath, StringComparison.OrdinalIgnoreCase);
    }

    internal static bool ExplorerShowsHiddenFiles()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
            return key?.GetValue("Hidden") is int value && value == 1;
        }
        catch (System.Security.SecurityException)
        {
            return false;
        }
    }

    private void AddFolder(string path, bool isCommon)
    {
        if (string.IsNullOrEmpty(path)) return;
        if (_folders.Any(f => string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase))) return;
        _folders.Add((path, isCommon));
    }

    public void Dispose()
    {
        _disposed = true;
        _debounce.Dispose();
        foreach (FileSystemWatcher w in _watchers)
            w.Dispose();
        _watchers.Clear();
    }
}

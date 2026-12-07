using System.IO;
using System.Windows.Threading;
using DeskFence.Models;
using DeskFence.Native;
using DeskFence.ViewModels;

namespace DeskFence.Services;

/// <summary>Portalın gösterdiği klasörün durumu.</summary>
public enum PortalStatus
{
    Loading,
    Ok,
    Missing,
    AccessDenied,
}

/// <summary>
/// Bir Klasör Portalı kutusunun içeriği: geçerli klasörü tarar, FileSystemWatcher ile canlı izler ve
/// kök klasörün altında gezinmeyi (alt klasöre gir / üst klasöre dön) yönetir.
/// Tarama portallara ayrılmış shell iş parçacığında yapılır; olaylar UI iş parçacığında tetiklenir.
/// </summary>
internal sealed class FolderPortalSource : IDisposable
{
    /// <summary>Çok büyük klasörlerde (ör. binlerce dosyalı İndirilenler) arayüzü korumak için üst sınır.</summary>
    public const int MaxItems = 2000;

    private static readonly TimeSpan DebounceDelay = TimeSpan.FromMilliseconds(250);

    private readonly ShellWorker _shell;
    private readonly IconService _icons;
    private readonly Dispatcher _dispatcher;
    private readonly Dictionary<string, DesktopItemViewModel> _vms = new(StringComparer.OrdinalIgnoreCase);
    private readonly Timer _debounce;
    private readonly DispatcherTimer _retry;
    private FileSystemWatcher? _watcher;
    private FileSystemWatcher? _parentWatcher;
    private List<DesktopItemViewModel> _items = new();
    private SortMode _sort;
    private int _generation;
    private bool _disposed;

    public FolderPortalSource(string rootPath, SortMode sort, ShellWorker shell, IconService icons, Dispatcher dispatcher)
    {
        RootPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootPath));
        if (RootPath.EndsWith(':')) RootPath += Path.DirectorySeparatorChar; // "D:" → "D:\"
        CurrentPath = RootPath;
        _sort = sort;
        _shell = shell;
        _icons = icons;
        _dispatcher = dispatcher;
        _debounce = new Timer(_ => _ = RefreshAsync(), null, Timeout.Infinite, Timeout.Infinite);

        // Klasör yokken (çıkarılmış disk, silinmiş klasör) ara ara yeniden dene.
        _retry = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(3) };
        _retry.Tick += (_, _) => Refresh();
    }

    public string RootPath { get; }

    public string CurrentPath { get; private set; }

    public bool CanGoBack => !PathEquals(CurrentPath, RootPath);

    public PortalStatus Status { get; private set; } = PortalStatus.Loading;

    /// <summary>Klasörde <see cref="MaxItems"/>'ten fazla öğe var ve liste kırpıldı.</summary>
    public bool IsTruncated { get; private set; }

    public IReadOnlyList<DesktopItemViewModel> Items => _items;

    public SortMode Sort
    {
        get => _sort;
        set
        {
            if (_sort == value) return;
            _sort = value;
            Refresh();
        }
    }

    /// <summary>İçerik veya durum değişti (UI iş parçacığında).</summary>
    public event EventHandler? Changed;

    /// <summary>Geçerli klasör değişti (UI iş parçacığında).</summary>
    public event EventHandler? Navigated;

    public void Start()
    {
        Watch();
        Refresh();
    }

    /// <summary>Kök klasörün altındaki bir klasöre girer. Kök dışına çıkılmaz.</summary>
    public bool Navigate(string folder)
    {
        folder = Path.TrimEndingDirectorySeparator(folder);
        if (_disposed || !IsUnderRoot(folder) || !Directory.Exists(folder)) return false;
        if (PathEquals(folder, CurrentPath)) return true;

        CurrentPath = PathEquals(folder, RootPath) ? RootPath : folder;
        _vms.Clear();
        _items = new List<DesktopItemViewModel>();
        Status = PortalStatus.Loading;
        IsTruncated = false;

        Watch();
        Navigated?.Invoke(this, EventArgs.Empty);
        Changed?.Invoke(this, EventArgs.Empty);
        Refresh();
        return true;
    }

    /// <summary>Bir üst klasöre döner (en fazla köke kadar).</summary>
    public void GoBack()
    {
        if (!CanGoBack) return;
        string? parent = Path.GetDirectoryName(CurrentPath);
        Navigate(parent is not null && IsUnderRoot(parent) ? parent : RootPath);
    }

    /// <summary>Kökten geçerli klasöre göreli yol ("Proje\src"); kökteyse boş.</summary>
    public string RelativePath => CanGoBack ? Path.GetRelativePath(RootPath, CurrentPath) : string.Empty;

    public void Refresh()
    {
        if (!_disposed)
            _ = RefreshAsync();
    }

    // ------------------------------------------------------------------ Tarama

    private sealed record ScanResult(List<DesktopItem> Items, PortalStatus Status, bool Truncated);

    private async Task RefreshAsync()
    {
        if (_disposed) return;
        int generation = Interlocked.Increment(ref _generation);
        string path = CurrentPath;

        ScanResult result;
        try
        {
            result = await _shell.InvokeAsync(() => Scan(path)).ConfigureAwait(false);
        }
        catch (TaskCanceledException)
        {
            return; // Kapatılıyor.
        }

        _ = _dispatcher.InvokeAsync(() => Apply(generation, path, result), DispatcherPriority.Background);
    }

    private static ScanResult Scan(string path)
    {
        try
        {
            if (!Directory.Exists(path))
                return new ScanResult(new List<DesktopItem>(), PortalStatus.Missing, false);

            bool showHidden = DesktopService.ExplorerShowsHiddenFiles();
            List<DesktopItem> items = DesktopService.ScanFolder(path, isCommon: false, showHidden, MaxItems + 1);
            bool truncated = items.Count > MaxItems;
            if (truncated) items.RemoveAt(items.Count - 1);
            return new ScanResult(items, PortalStatus.Ok, truncated);
        }
        catch (UnauthorizedAccessException)
        {
            return new ScanResult(new List<DesktopItem>(), PortalStatus.AccessDenied, false);
        }
        catch (Exception ex) when (ex is IOException)
        {
            Logger.Error($"Portal klasörü okunamadı: {path}", ex);
            return new ScanResult(new List<DesktopItem>(), Directory.Exists(path) ? PortalStatus.AccessDenied : PortalStatus.Missing, false);
        }
    }

    private void Apply(int generation, string path, ScanResult result)
    {
        if (_disposed || generation != _generation || !PathEquals(path, CurrentPath)) return; // Eski tarama.

        if (result.Status == PortalStatus.Missing && CanGoBack)
        {
            // Girilen alt klasör silindi/taşındı: var olan en yakın üst klasöre çık.
            string? up = Path.GetDirectoryName(CurrentPath);
            while (up is not null && IsUnderRoot(up) && !PathEquals(up, RootPath) && !Directory.Exists(up))
                up = Path.GetDirectoryName(up);
            Navigate(up is not null && IsUnderRoot(up) ? up : RootPath);
            return;
        }

        if (result.Status == PortalStatus.Missing)
        {
            if (!_retry.IsEnabled) _retry.Start();
        }
        else if (_retry.IsEnabled)
        {
            _retry.Stop();
            Watch(); // Klasör geri geldi (ör. disk takıldı): izlemeyi yeniden kur.
        }

        result.Items.Sort(_sort switch
        {
            SortMode.Date => DesktopService.CompareByDate,
            SortMode.Type => DesktopService.CompareByType,
            _ => DesktopService.CompareByName,
        });

        var alive = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<DesktopItemViewModel>(result.Items.Count);
        foreach (DesktopItem item in result.Items)
        {
            alive.Add(item.FullPath);
            if (_vms.TryGetValue(item.FullPath, out DesktopItemViewModel? vm))
            {
                if (vm.Update(item))
                    _ = LoadIconAsync(vm);
            }
            else
            {
                vm = new DesktopItemViewModel(item);
                _vms[item.FullPath] = vm;
                _ = LoadIconAsync(vm);
            }
            list.Add(vm);
        }
        foreach (string gone in _vms.Keys.Where(k => !alive.Contains(k)).ToList())
            _vms.Remove(gone);

        _items = list;
        Status = result.Status;
        IsTruncated = result.Truncated;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private async Task LoadIconAsync(DesktopItemViewModel vm)
    {
        try
        {
            vm.Icon = await _icons.GetIconAsync(vm.FullPath); // Devamı UI iş parçacığında.
        }
        catch (TaskCanceledException)
        {
        }
        catch (Exception ex)
        {
            Logger.Error($"İkon yüklenemedi: {vm.FullPath}", ex);
        }
    }

    // ------------------------------------------------------------------ İzleme

    private void Watch()
    {
        StopWatching();
        if (_disposed) return;

        try
        {
            if (Directory.Exists(CurrentPath))
            {
                _watcher = new FileSystemWatcher(CurrentPath)
                {
                    IncludeSubdirectories = false,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName
                                 | NotifyFilters.Attributes | NotifyFilters.LastWrite,
                    InternalBufferSize = 64 * 1024,
                };
                _watcher.Created += OnChanged;
                _watcher.Deleted += OnChanged;
                _watcher.Changed += OnChanged;
                _watcher.Renamed += OnRenamed;
                _watcher.Error += OnError;
                _watcher.EnableRaisingEvents = true;
            }

            // Geçerli klasörün kendisi silinir/yeniden adlandırılırsa üst klasörde görünür.
            string? parent = Path.GetDirectoryName(CurrentPath);
            if (parent is not null && Directory.Exists(parent))
            {
                _parentWatcher = new FileSystemWatcher(parent, Path.GetFileName(CurrentPath))
                {
                    IncludeSubdirectories = false,
                    NotifyFilter = NotifyFilters.DirectoryName,
                };
                _parentWatcher.Deleted += OnChanged;
                _parentWatcher.Renamed += OnChanged;
                _parentWatcher.EnableRaisingEvents = true;
            }
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            Logger.Error($"Portal klasörü izlenemiyor: {CurrentPath}", ex);
        }
    }

    private void StopWatching()
    {
        _watcher?.Dispose();
        _watcher = null;
        _parentWatcher?.Dispose();
        _parentWatcher = null;
    }

    private void OnChanged(object sender, FileSystemEventArgs e) => ScheduleRefresh();

    private void OnRenamed(object sender, RenamedEventArgs e)
    {
        // Görünüm modelini yeni yola taşı: seçim ve ikon korunur.
        string oldPath = e.OldFullPath, newPath = e.FullPath;
        _dispatcher.InvokeAsync(() =>
        {
            if (!_vms.ContainsKey(newPath) && _vms.Remove(oldPath, out DesktopItemViewModel? vm))
                _vms[newPath] = vm;
        });
        ScheduleRefresh();
    }

    private void OnError(object sender, ErrorEventArgs e)
    {
        Logger.Error("Portal izleyici hatası; yeniden taranıyor.", e.GetException());
        _dispatcher.InvokeAsync(Watch);
        ScheduleRefresh();
    }

    private void ScheduleRefresh()
    {
        if (!_disposed)
            _debounce.Change(DebounceDelay, Timeout.InfiniteTimeSpan);
    }

    // ------------------------------------------------------------------ Yardımcılar

    private bool IsUnderRoot(string path)
    {
        if (PathEquals(path, RootPath)) return true;
        string root = RootPath.EndsWith(Path.DirectorySeparatorChar) ? RootPath : RootPath + Path.DirectorySeparatorChar;
        return path.StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }

    private static bool PathEquals(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b), StringComparison.OrdinalIgnoreCase);

    public void Dispose()
    {
        _disposed = true;
        _retry.Stop();
        _debounce.Dispose();
        StopWatching();
    }
}

using System.Collections.Specialized;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using static DeskFence.Native.ShellNativeMethods;

namespace DeskFence.Services;

/// <summary>
/// Simge sağ tık menüsündeki dosya işlemleri. Silme ve yeniden adlandırma Explorer'ın SHFileOperation'ı ile
/// yapılır: Geri Dönüşüm Kutusu kullanılır (kalıcı silme yok), işlem Explorer'da Ctrl+Z ile geri alınabilir ve
/// izin/çakışma pencereleri Windows'un kendi pencereleridir.
/// </summary>
internal static class ShellFileActions
{
    private static readonly char[] InvalidNameChars = Path.GetInvalidFileNameChars();

    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>Öğeleri Geri Dönüşüm Kutusu'na taşır. Windows'un onay penceresi sistem ayarına göre çıkar.</summary>
    public static Task RecycleAsync(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return Task.CompletedTask;
        return RunStaAsync("DeskFence.Recycle", () =>
        {
            var op = new SHFILEOPSTRUCT
            {
                hwnd = IntPtr.Zero,
                wFunc = FO_DELETE,
                pFrom = string.Join('\0', paths) + '\0',
                pTo = null!,
                // ALLOWUNDO = Geri Dönüşüm Kutusu. Gidemeyecekse (ağ yolu, çok büyük) Windows önce sorar.
                fFlags = (ushort)(FOF_ALLOWUNDO | FOF_WANTNUKEWARNING),
            };
            int hr = SHFileOperation(ref op);
            if (hr != 0 && !op.fAnyOperationsAborted)
                throw new IOException($"Geri Dönüşüm Kutusu'na taşınamadı (kod 0x{hr:X}).");
        });
    }

    /// <summary>
    /// Yeni adı doğrular. Geçersizse kullanıcıya gösterilecek açıklamayı döner, geçerliyse null.
    /// </summary>
    public static string? ValidateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Ad boş olamaz.";
        if (name.IndexOfAny(InvalidNameChars) >= 0)
            return "Ad şu karakterleri içeremez:  \\ / : * ? \" < > |";
        if (name.EndsWith('.') || name.EndsWith(' ')) return "Ad nokta veya boşlukla bitemez.";
        string stem = name.Split('.')[0];
        if (ReservedNames.Contains(stem)) return $"\"{stem}\" Windows'ta ayrılmış bir addır.";
        return null;
    }

    /// <summary>
    /// Öğeyi aynı klasörde yeniden adlandırır. Kullanıcıya gösterilmesi gereken bir sorun varsa
    /// (geçersiz ad, aynı adda öğe var) mesaj kutusu gösterir ve false döner.
    /// </summary>
    public static async Task<bool> RenameAsync(string path, string newName)
    {
        newName = newName.Trim();
        string oldName = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        if (newName == oldName) return false;

        if (ValidateName(newName) is string problem)
        {
            ShowWarning($"\"{newName}\" olarak yeniden adlandırılamadı.\n\n{problem}");
            return false;
        }

        string dir = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(path)) ?? string.Empty;
        string target = Path.Combine(dir, newName);
        bool caseOnly = string.Equals(oldName, newName, StringComparison.OrdinalIgnoreCase);
        if (!caseOnly && (File.Exists(target) || Directory.Exists(target)))
        {
            ShowWarning($"Bu konumda \"{newName}\" adında bir öğe zaten var.");
            return false;
        }

        try
        {
            await RunStaAsync("DeskFence.Rename", () =>
            {
                var op = new SHFILEOPSTRUCT
                {
                    hwnd = IntPtr.Zero,
                    wFunc = FO_RENAME,
                    pFrom = path + '\0',
                    pTo = target + '\0',
                    fFlags = FOF_ALLOWUNDO,
                };
                int hr = SHFileOperation(ref op);
                if (hr != 0 && !op.fAnyOperationsAborted)
                    throw new IOException($"Yeniden adlandırma başarısız (kod 0x{hr:X}).");
            });
            Logger.Info($"Yeniden adlandırıldı: {path} → {newName}");
            return true;
        }
        catch (Exception ex)
        {
            Logger.Error($"Yeniden adlandırılamadı: {path}", ex);
            ShowWarning($"\"{oldName}\" yeniden adlandırılamadı.\n\n{ex.Message}");
            return false;
        }
    }

    /// <summary>Dosyaları panoya Explorer'ın anlayacağı biçimde kopyalar (Explorer'da Yapıştır ile kopyalanır).</summary>
    public static void CopyToClipboard(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return;
        var files = new StringCollection();
        files.AddRange(paths.ToArray());

        var data = new DataObject();
        data.SetFileDropList(files);
        data.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(1))); // DROPEFFECT_COPY
        try
        {
            Clipboard.SetDataObject(data, copy: true);
        }
        catch (Exception ex) when (ex is COMException or ExternalException)
        {
            Logger.Error("Pano kullanılamıyor.", ex);
            ShowWarning("Pano şu anda başka bir uygulama tarafından kullanılıyor. Lütfen tekrar deneyin.");
        }
    }

    /// <summary>
    /// Explorer'ı açıp öğeleri seçili gösterir (her klasör için bir pencere).
    /// SHOpenFolderAndSelectItems, "explorer /select" yerine çoklu seçimi de destekler.
    /// </summary>
    public static Task RevealInFolderAsync(IReadOnlyList<string> paths)
    {
        var groups = paths
            .GroupBy(p => Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(p)) ?? string.Empty,
                StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Key.Length > 0)
            .ToList();

        return RunStaAsync("DeskFence.Reveal", () =>
        {
            foreach (var group in groups)
            {
                IntPtr folder = ILCreateFromPathW(group.Key);
                var children = group.Select(ILCreateFromPathW).Where(p => p != IntPtr.Zero).ToArray();
                try
                {
                    if (folder == IntPtr.Zero) continue;
                    IntPtr[] relative = children.Select(ILFindLastID).ToArray(); // Klasöre göreli öğe kimlikleri.
                    int hr = SHOpenFolderAndSelectItems(folder, (uint)relative.Length, relative, 0);
                    if (hr != 0)
                        Logger.Error($"Klasörde gösterilemedi (0x{hr:X}): {group.Key}");
                }
                finally
                {
                    foreach (IntPtr c in children) ILFree(c);
                    if (folder != IntPtr.Zero) ILFree(folder);
                }
            }
        });
    }

    /// <summary>
    /// Windows'un Özellikler penceresini açar. Aynı klasördeki birden çok öğe için tek ortak pencere
    /// (SHMultiFileProperties), aksi halde ilk öğenin penceresi. UI iş parçacığında çağrılmalıdır:
    /// özellik sayfası kendi iş parçacığında açılır, çağıran beklemez.
    /// </summary>
    public static void ShowProperties(IReadOnlyList<string> paths, IntPtr owner)
    {
        if (paths.Count == 0) return;

        if (paths.Count > 1 && TryShowMultiProperties(paths))
            return;

        var info = new SHELLEXECUTEINFO
        {
            cbSize = Marshal.SizeOf<SHELLEXECUTEINFO>(),
            fMask = SEE_MASK_INVOKEIDLIST,
            hwnd = owner,
            lpVerb = "properties",
            lpFile = paths[0],
            nShow = SW_SHOW,
        };
        if (!ShellExecuteEx(ref info))
        {
            int error = Marshal.GetLastWin32Error();
            Logger.Error($"Özellikler açılamadı (Win32 {error}): {paths[0]}");
        }
    }

    private static bool TryShowMultiProperties(IReadOnlyList<string> paths)
    {
        string? parent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(paths[0]));
        if (parent is null || paths.Any(p => !string.Equals(
                Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(p)), parent, StringComparison.OrdinalIgnoreCase)))
            return false; // Farklı klasörler (ör. kullanıcı + ortak masaüstü): tek pencere oluşturulamaz.

        IntPtr folder = ILCreateFromPathW(parent);
        var absolute = paths.Select(ILCreateFromPathW).ToArray();
        try
        {
            if (folder == IntPtr.Zero || absolute.Any(p => p == IntPtr.Zero)) return false;
            IntPtr[] relative = absolute.Select(ILFindLastID).ToArray(); // Klasöre göreli tek öğe kimlikleri.

            Guid iid = IID_IDataObject;
            if (SHCreateDataObject(folder, (uint)relative.Length, relative, IntPtr.Zero, ref iid, out object obj) != 0)
                return false;
            try
            {
                return SHMultiFileProperties((System.Runtime.InteropServices.ComTypes.IDataObject)obj, 0) == 0;
            }
            finally
            {
                Marshal.ReleaseComObject(obj);
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            Logger.Error("Çoklu özellikler penceresi açılamadı.", ex);
            return false;
        }
        finally
        {
            foreach (IntPtr p in absolute) if (p != IntPtr.Zero) ILFree(p);
            if (folder != IntPtr.Zero) ILFree(folder);
        }
    }

    /// <summary>Shell işlemini ayrı, kısa ömürlü bir STA iş parçacığında yürütür (UI beklemez).</summary>
    private static Task RunStaAsync(string name, Action action)
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                action();
                tcs.SetResult();
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        })
        {
            IsBackground = true,
            Name = name,
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return tcs.Task;
    }

    private static void ShowWarning(string message) =>
        MessageBox.Show(message, "DeskFence", MessageBoxButton.OK, MessageBoxImage.Warning);
}

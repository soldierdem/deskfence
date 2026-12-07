using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using static DeskFence.Native.ShellNativeMethods;

namespace DeskFence.Services;

/// <summary>Dışarıdan bırakılan öğenin masaüstüne nasıl alınacağı.</summary>
public enum ImportMode
{
    Copy,
    Move,
    Link,
}

/// <summary>
/// Explorer'dan bırakılan dosyaları masaüstüne kopyalar/taşır veya kısayolunu oluşturur.
/// Kopyalama/taşıma Explorer'ın SHFileOperation'ı ile yapılır: büyük dosyalarda ilerleme penceresi
/// çıkar ve işlem Explorer'da Ctrl+Z ile geri alınabilir.
/// </summary>
internal static class FileImportService
{
    /// <summary>
    /// Her kaynak için masaüstünde çakışmayan bir hedef yol belirler ("ad (2).uzantı").
    /// Hedefler önceden bilindiği için bırakılan öğeler doğru kutuya hemen atanabilir.
    /// </summary>
    public static IReadOnlyList<string> PlanDestinations(IReadOnlyList<string> sources, string desktopFolder, ImportMode mode)
    {
        var planned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>(sources.Count);

        foreach (string source in sources)
        {
            string name = Path.GetFileName(source.TrimEnd(Path.DirectorySeparatorChar));
            if (string.IsNullOrEmpty(name))
                name = "Sürücü"; // C:\ gibi bir kök bırakıldı.

            bool linkToLink = mode == ImportMode.Link && source.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase);
            string fileName = mode == ImportMode.Link && !linkToLink ? $"{name} - Kısayol.lnk" : name;

            bool isFolderCopy = mode != ImportMode.Link && Directory.Exists(source);
            string dest = MakeUnique(desktopFolder, fileName, planned, splitExtension: !isFolderCopy);
            planned.Add(dest);
            result.Add(dest);
        }
        return result;
    }

    /// <summary>İşlemi ayrı bir STA iş parçacığında yürütür (UI ve sürükleme kaynağı beklemez).</summary>
    public static Task RunAsync(IReadOnlyList<string> sources, IReadOnlyList<string> destinations, ImportMode mode)
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                if (mode == ImportMode.Link)
                    CreateShortcuts(sources, destinations);
                else
                    ShellCopyOrMove(sources, destinations, mode == ImportMode.Move);
                tcs.SetResult();
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        })
        {
            IsBackground = true,
            Name = "DeskFence.Import",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return tcs.Task;
    }

    private static void ShellCopyOrMove(IReadOnlyList<string> sources, IReadOnlyList<string> destinations, bool move)
    {
        var op = new SHFILEOPSTRUCT
        {
            hwnd = IntPtr.Zero, // Sahipsiz: ilerleme penceresi fence'in arkasında kalmasın.
            wFunc = move ? FO_MOVE : FO_COPY,
            pFrom = string.Join('\0', sources) + '\0',
            pTo = string.Join('\0', destinations) + '\0',
            fFlags = (ushort)(FOF_MULTIDESTFILES | FOF_ALLOWUNDO | FOF_NOCONFIRMMKDIR),
        };

        int hr = SHFileOperation(ref op);
        if (hr != 0 && !op.fAnyOperationsAborted)
            throw new IOException($"Dosya işlemi başarısız (kod 0x{hr:X}).");
    }

    private static void CreateShortcuts(IReadOnlyList<string> sources, IReadOnlyList<string> destinations)
    {
        for (int i = 0; i < sources.Count; i++)
        {
            string source = sources[i];
            string dest = destinations[i];

            if (source.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(source, dest); // Kısayolun kısayolu yerine kısayolun kendisi.
                continue;
            }

            var link = (IShellLinkW)new ShellLink();
            try
            {
                link.SetPath(source);
                string? dir = Directory.Exists(source) ? source : Path.GetDirectoryName(source);
                if (!string.IsNullOrEmpty(dir))
                    link.SetWorkingDirectory(dir);
                ((IPersistFile)link).Save(dest, true);
            }
            finally
            {
                Marshal.ReleaseComObject(link);
            }
        }
    }

    private static string MakeUnique(string folder, string fileName, HashSet<string> planned, bool splitExtension)
    {
        string candidate = Path.Combine(folder, fileName);
        if (!Exists(candidate, planned))
            return candidate;

        // .lnk için "Ad - Kısayol (2).lnk"; klasörlerde (ör. "Proje.v2") nokta uzantı sayılmaz.
        string stem = splitExtension ? Path.GetFileNameWithoutExtension(fileName) : fileName;
        string ext = splitExtension ? Path.GetExtension(fileName) : string.Empty;
        for (int n = 2; ; n++)
        {
            candidate = Path.Combine(folder, $"{stem} ({n}){ext}");
            if (!Exists(candidate, planned))
                return candidate;
        }
    }

    private static bool Exists(string path, HashSet<string> planned) =>
        planned.Contains(path) || File.Exists(path) || Directory.Exists(path);
}

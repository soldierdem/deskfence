using System.Windows;

namespace DeskFence.Services;

/// <summary>Simge sağ tık menüsündeki tek bir komut.</summary>
public sealed class ItemCommand
{
    public required string Header { get; init; }

    public required Action Execute { get; init; }

    /// <summary>Menüde sağda gösterilen kısayol metni (ör. "F2").</summary>
    public string? InputGesture { get; init; }

    /// <summary>Varsayılan komut (çift tıkla aynı); kalın gösterilir.</summary>
    public bool IsDefault { get; init; }

    public bool IsEnabled { get; init; } = true;

    /// <summary>Bu komuttan önce ayırıcı çizgi çizilsin mi?</summary>
    public bool BeginsGroup { get; init; }
}

/// <summary>Menünün açıldığı bağlam: seçili öğeler ve kutunun sağladığı işlemler.</summary>
/// <param name="Paths">Seçili öğelerin tam yolları, görüntüleme sırasıyla.</param>
/// <param name="Owner">Menüyü açan kutu penceresi.</param>
/// <param name="IsPortal">Kutu bir Klasör Portalı mı?</param>
/// <param name="Open">Çift tıkla aynı açma işlemi (portalda klasörler kutu içinde açılır).</param>
/// <param name="BeginRename">Tek öğe için satır içi yeniden adlandırmayı başlatır.</param>
public sealed record ItemCommandContext(
    IReadOnlyList<string> Paths,
    Window Owner,
    bool IsPortal,
    Action Open,
    Action BeginRename);

/// <summary>
/// Simge sağ tık menüsüne komut sağlayan bileşen. Menü, <see cref="FenceManager.ItemCommandProviders"/>
/// listesindeki sağlayıcıların komutları sırayla eklenerek kurulur.
/// <para>
/// Genişletme noktası: Windows'un gerçek kabuk menüsü için bir <c>ShellContextMenuProvider</c> eklenebilir.
/// Bu sağlayıcı, öğelerin üst klasörünün IShellFolder'ından GetUIObjectOf ile IContextMenu alır;
/// "Diğer seçenekler" komutunda CreatePopupMenu + IContextMenu.QueryContextMenu ile menüyü doldurur,
/// TrackPopupMenuEx ile gösterir ve seçilen komutu IContextMenu.InvokeCommand ile çalıştırır.
/// Alt menülerin (Gönder, Birlikte aç) çizilmesi için sahip pencerede WM_INITMENUPOPUP / WM_DRAWITEM /
/// WM_MEASUREITEM mesajları IContextMenu2/3'e iletilmelidir (HwndSource.AddHook ile).
/// Bunların hepsi DeskFence'in kendi işleminde çalışır; Explorer'a DLL enjeksiyonu gerekmez.
/// </para>
/// </summary>
public interface IItemCommandProvider
{
    IEnumerable<ItemCommand> GetCommands(ItemCommandContext context);
}

/// <summary>DeskFence'in yerleşik dosya komutları.</summary>
public sealed class BuiltInItemCommands : IItemCommandProvider
{
    public IEnumerable<ItemCommand> GetCommands(ItemCommandContext context)
    {
        IReadOnlyList<string> paths = context.Paths;
        bool single = paths.Count == 1;
        IntPtr owner = new System.Windows.Interop.WindowInteropHelper(context.Owner).Handle;

        yield return new ItemCommand
        {
            Header = "Aç",
            InputGesture = "Enter",
            IsDefault = true,
            Execute = context.Open,
        };

        // Sanal sistem simgeleri (Bu Bilgisayar, Geri Dönüşüm Kutusu, Denetim Masası vb.): dosya işlemleri uygulanmaz.
        if (paths.Any(DesktopService.IsVirtualShellPath))
        {
            if (single && string.Equals(paths[0], DesktopService.RecycleBinPath, StringComparison.OrdinalIgnoreCase))
            {
                yield return new ItemCommand
                {
                    Header = "Geri Dönüşüm Kutusu'nu Boşalt",
                    BeginsGroup = true,
                    Execute = () => _ = Task.Run(() => Native.ShellNativeMethods.SHEmptyRecycleBin(owner, null, 0)),
                };
            }
            yield break;
        }

        yield return new ItemCommand
        {
            Header = "Klasörde Göster",
            Execute = () => _ = ShellFileActions.RevealInFolderAsync(paths),
        };
        yield return new ItemCommand
        {
            Header = "Kopyala",
            InputGesture = "Ctrl+C",
            BeginsGroup = true,
            Execute = () => ShellFileActions.CopyToClipboard(paths),
        };
        yield return new ItemCommand
        {
            Header = "Yeniden Adlandır",
            InputGesture = "F2",
            IsEnabled = single,
            Execute = context.BeginRename,
        };
        yield return new ItemCommand
        {
            Header = "Geri Dönüşüm Kutusu'na Taşı",
            InputGesture = "Del",
            Execute = () => _ = RecycleAsync(paths),
        };
        yield return new ItemCommand
        {
            Header = "Özellikler",
            InputGesture = "Alt+Enter",
            BeginsGroup = true,
            Execute = () => ShellFileActions.ShowProperties(paths, owner),
        };
    }

    private static async Task RecycleAsync(IReadOnlyList<string> paths)
    {
        try
        {
            await ShellFileActions.RecycleAsync(paths);
        }
        catch (Exception ex)
        {
            Logger.Error("Geri Dönüşüm Kutusu'na taşınamadı.", ex);
            MessageBox.Show($"Öğeler Geri Dönüşüm Kutusu'na taşınamadı.\n\n{ex.Message}", "DeskFence",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}

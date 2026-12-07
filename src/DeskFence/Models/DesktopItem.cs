namespace DeskFence.Models;

/// <summary>Masaüstündeki tek bir dosya, klasör veya kısayolun anlık görüntüsü (değişmez).</summary>
/// <param name="FullPath">Tam dosya sistemi yolu.</param>
/// <param name="DisplayName">Explorer'ın gösterdiği ad (.lnk/.url uzantısı gizli).</param>
/// <param name="IsFolder">Klasör mü?</param>
/// <param name="IsShortcut">.lnk veya .url kısayolu mu?</param>
/// <param name="IsCommon">Ortak (Public) masaüstünden mi geliyor?</param>
/// <param name="LastWriteUtc">Son değişiklik zamanı; değişirse ikon yeniden yüklenir.</param>
public sealed record DesktopItem(
    string FullPath,
    string DisplayName,
    bool IsFolder,
    bool IsShortcut,
    bool IsCommon,
    DateTime LastWriteUtc);

using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using DeskFence.Models;

namespace DeskFence.ViewModels;

/// <summary>Fence ızgarasında gösterilen bir masaüstü öğesi. Yeniden taramalarda aynı nesne korunur.</summary>
public sealed class DesktopItemViewModel : INotifyPropertyChanged
{
    private DesktopItem _item;
    private ImageSource? _icon;
    private bool _isRenaming;
    private bool _isDragging;

    public DesktopItemViewModel(DesktopItem item)
    {
        _item = item;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public DesktopItem Item => _item;

    public string FullPath => _item.FullPath;

    public string DisplayName => _item.DisplayName;

    /// <summary>Tooltip: tam ad ve konumu.</summary>
    public string ToolTip => _item.IsCommon ? $"{_item.DisplayName}\n(Ortak masaüstü)" : _item.DisplayName;

    public ImageSource? Icon
    {
        get => _icon;
        set
        {
            if (ReferenceEquals(_icon, value)) return;
            _icon = value;
            OnPropertyChanged();
        }
    }

    /// <summary>Simgenin adı satır içinde düzenleniyor mu (ad yerine metin kutusu gösterilir)?</summary>
    public bool IsRenaming
    {
        get => _isRenaming;
        set
        {
            if (_isRenaming == value) return;
            _isRenaming = value;
            OnPropertyChanged();
        }
    }

    /// <summary>Simge şu anda kutu içinde sürüklenerek yeniden sıralanıyor mu?</summary>
    public bool IsDragging
    {
        get => _isDragging;
        set
        {
            if (_isDragging == value) return;
            _isDragging = value;
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Yeni tarama sonucunu uygular (yeniden adlandırmada yol da değişebilir).
    /// İkonun yeniden yüklenmesi gerekiyorsa (dosya değişti ya da uzantısı değişti) true döner.
    /// </summary>
    public bool Update(DesktopItem item)
    {
        DesktopItem old = _item;
        _item = item;

        if (!string.Equals(old.FullPath, item.FullPath, StringComparison.Ordinal))
            OnPropertyChanged(nameof(FullPath));
        if (old.DisplayName != item.DisplayName || old.IsCommon != item.IsCommon)
        {
            OnPropertyChanged(nameof(DisplayName));
            OnPropertyChanged(nameof(ToolTip));
        }
        return old.LastWriteUtc != item.LastWriteUtc
            || old.IsFolder != item.IsFolder
            || !string.Equals(System.IO.Path.GetExtension(old.FullPath), System.IO.Path.GetExtension(item.FullPath),
                StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>UI Otomasyonu / erişilebilirlik için görünen ad.</summary>
    public override string ToString() => DisplayName;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

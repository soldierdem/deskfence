namespace DeskFence.Models;

/// <summary>Sıralama kuralının ölçütü.</summary>
public enum RuleKind
{
    /// <summary>Uzantı listesi, ör. ".pdf, .docx".</summary>
    Extension,

    /// <summary>Hazır dosya türü kategorisi (<see cref="ItemCategory"/>).</summary>
    Category,

    /// <summary>Dosya adında geçen kelime(ler), ör. "fatura, makbuz".</summary>
    NameContains,
}

/// <summary>Hazır dosya türü kategorileri.</summary>
public enum ItemCategory
{
    Folders,
    Shortcuts,
    Images,
    Documents,
    Videos,
    Music,
    Archives,
    Programs,
}

/// <summary>
/// Bir kutuya ait otomatik sıralama kuralı. Masaüstüne yeni bir öğe gelince kutular layout sırasıyla,
/// her kutunun kuralları kendi sırasıyla denenir; ilk eşleşen kutu öğeyi alır.
/// </summary>
public sealed class SortRule
{
    public RuleKind Kind { get; set; } = RuleKind.Extension;

    /// <summary>
    /// Extension / NameContains için virgül, noktalı virgül veya boşlukla ayrılmış değerler;
    /// Category için <see cref="ItemCategory"/> adı.
    /// </summary>
    public string Value { get; set; } = string.Empty;

    public SortRule Clone() => new() { Kind = Kind, Value = Value };
}

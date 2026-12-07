using System.Globalization;
using System.IO;
using DeskFence.Models;

namespace DeskFence.Services;

/// <summary>Sıralama kurallarını bir dosya/klasör yoluna uygular. Saf mantık; dosya sistemine dokunmaz.</summary>
public static class SortRuleEngine
{
    private static readonly char[] ListSeparators = { ',', ';', ' ', '\t' };
    private static readonly char[] PhraseSeparators = { ',', ';' }; // "yıllık rapor" tek ifade kalsın.

    private static readonly Dictionary<ItemCategory, HashSet<string>> CategoryExtensions = new()
    {
        [ItemCategory.Images] = Set(".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".tif", ".tiff", ".ico",
            ".svg", ".heic", ".heif", ".avif", ".raw", ".cr2", ".nef", ".psd"),
        [ItemCategory.Documents] = Set(".pdf", ".doc", ".docx", ".odt", ".rtf", ".txt", ".md", ".xls", ".xlsx",
            ".ods", ".csv", ".ppt", ".pptx", ".odp", ".epub", ".xps"),
        [ItemCategory.Videos] = Set(".mp4", ".mkv", ".avi", ".mov", ".wmv", ".webm", ".flv", ".m4v", ".mpg", ".mpeg", ".3gp"),
        [ItemCategory.Music] = Set(".mp3", ".wav", ".flac", ".aac", ".ogg", ".m4a", ".wma", ".opus", ".mid", ".midi"),
        [ItemCategory.Archives] = Set(".zip", ".rar", ".7z", ".tar", ".gz", ".bz2", ".xz", ".tgz", ".iso", ".cab"),
        [ItemCategory.Programs] = Set(".exe", ".msi", ".bat", ".cmd", ".ps1", ".com", ".appx", ".msix"),
        [ItemCategory.Shortcuts] = Set(".lnk", ".url"),
    };

    /// <summary>Kategorilerin Türkçe adları (kural düzenleyicide ve özetlerde).</summary>
    public static readonly IReadOnlyDictionary<ItemCategory, string> CategoryNames = new Dictionary<ItemCategory, string>
    {
        [ItemCategory.Folders] = "Klasörler",
        [ItemCategory.Shortcuts] = "Kısayollar",
        [ItemCategory.Images] = "Görseller",
        [ItemCategory.Documents] = "Belgeler",
        [ItemCategory.Videos] = "Videolar",
        [ItemCategory.Music] = "Müzik",
        [ItemCategory.Archives] = "Arşivler",
        [ItemCategory.Programs] = "Programlar",
    };

    /// <summary>Kural bu öğeye uyuyor mu?</summary>
    public static bool Matches(SortRule rule, string fullPath, bool isFolder)
    {
        string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(fullPath));
        if (name.Length == 0) return false;

        switch (rule.Kind)
        {
            case RuleKind.Extension:
                if (isFolder) return false; // "Proje.v2" gibi klasör adlarındaki nokta uzantı değildir.
                string ext = Path.GetExtension(name);
                return ext.Length > 0 && SplitValues(rule.Value)
                    .Any(v => string.Equals(NormalizeExtension(v), ext, StringComparison.OrdinalIgnoreCase));

            case RuleKind.Category:
                if (!Enum.TryParse(rule.Value, out ItemCategory category)) return false;
                if (category == ItemCategory.Folders) return isFolder;
                return !isFolder && CategoryExtensions.TryGetValue(category, out HashSet<string>? set)
                       && set.Contains(Path.GetExtension(name));

            case RuleKind.NameContains:
                return SplitValues(rule.Value, PhraseSeparators).Any(word => ContainsIgnoreCase(name, word));

            default:
                return false;
        }
    }

    /// <summary>Kutunun veya sekmenin kurallarından herhangi biri öğeye uyuyor mu?</summary>
    public static bool AnyMatches(IFenceBucket bucket, string fullPath, bool isFolder) =>
        !bucket.IsFolderPortal && bucket.Rules.Any(r => Matches(r, fullPath, isFolder));

    /// <summary>Kutular/sekmeler verilen sırayla denenir; kuralı öğeye uyan ilk birim (yoksa null).</summary>
    public static IFenceBucket? FindTarget(IEnumerable<IFenceBucket> buckets, string fullPath, bool isFolder) =>
        buckets.FirstOrDefault(b => AnyMatches(b, fullPath, isFolder));

    /// <summary>Kuralın kısa açıklaması: "Uzantı: .pdf, .docx".</summary>
    public static string Describe(SortRule rule) => rule.Kind switch
    {
        RuleKind.Extension => "Uzantı: " + string.Join(", ", SplitValues(rule.Value).Select(NormalizeExtension)),
        RuleKind.Category => "Tür: " + (Enum.TryParse(rule.Value, out ItemCategory c) ? CategoryNames[c] : rule.Value),
        RuleKind.NameContains => "Adında geçen: " + string.Join(", ", SplitValues(rule.Value, PhraseSeparators).Select(v => $"\"{v}\"")),
        _ => rule.Value,
    };

    /// <summary>".pdf, docx;.TXT" → [".pdf", ".docx", ".txt"] gibi düzenli bir değer metni üretir.</summary>
    public static string NormalizeExtensions(string value) =>
        string.Join(", ", SplitValues(value).Select(NormalizeExtension).Distinct(StringComparer.OrdinalIgnoreCase));

    private static IEnumerable<string> SplitValues(string? value, char[]? separators = null) =>
        (value ?? string.Empty).Split(separators ?? ListSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string NormalizeExtension(string v)
    {
        v = v.Trim().TrimStart('*').ToLowerInvariant();
        return v.StartsWith('.') ? v : "." + v;
    }

    /// <summary>Türkçe I/İ farkına dayanıklı büyük/küçük harf duyarsız arama.</summary>
    private static bool ContainsIgnoreCase(string text, string word) =>
        text.Contains(word, StringComparison.InvariantCultureIgnoreCase)
        || CultureInfo.CurrentCulture.CompareInfo.IndexOf(text, word, CompareOptions.IgnoreCase) >= 0;

    private static HashSet<string> Set(params string[] items) => new(items, StringComparer.OrdinalIgnoreCase);
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DeskFence.Models;
using DeskFence.Services;

namespace DeskFence.Views;

/// <summary>Bir kutunun otomatik sıralama kurallarını düzenler. Değişiklikler yalnızca Kaydet'le uygulanır.</summary>
public partial class RulesWindow : Window
{
    private readonly List<SortRule> _rules;

    public RulesWindow(string fenceTitle, IEnumerable<SortRule> rules)
    {
        InitializeComponent();
        Title = $"Sıralama Kuralları — {fenceTitle}";
        HeaderText.Text = $"\"{fenceTitle}\" kutusunun kuralları";
        _rules = rules.Select(r => r.Clone()).ToList();

        foreach ((ItemCategory category, string name) in SortRuleEngine.CategoryNames)
            CategoryBox.Items.Add(new ComboBoxItem { Content = name, Tag = category.ToString() });
        CategoryBox.SelectedIndex = 0;

        RefreshList();
        UpdateKindUi();
        Loaded += (_, _) => ValueBox.Focus();
    }

    /// <summary>Kaydedilen kurallar (DialogResult true ise).</summary>
    public IReadOnlyList<SortRule> Rules => _rules;

    /// <summary>Kullanıcı "Kaydet ve Şimdi Uygula" dedi mi?</summary>
    public bool ApplyNow { get; private set; }

    private RuleKind SelectedKind =>
        KindBox.SelectedItem is ComboBoxItem { Tag: string tag } && Enum.TryParse(tag, out RuleKind kind) ? kind : RuleKind.Extension;

    private void RefreshList(int select = -1)
    {
        RuleList.Items.Clear();
        for (int i = 0; i < _rules.Count; i++)
            RuleList.Items.Add($"{i + 1}.  {SortRuleEngine.Describe(_rules[i])}");

        EmptyText.Visibility = _rules.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (select >= 0 && select < _rules.Count)
            RuleList.SelectedIndex = select;
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        int i = RuleList.SelectedIndex;
        UpButton.IsEnabled = i > 0;
        DownButton.IsEnabled = i >= 0 && i < _rules.Count - 1;
        RemoveButton.IsEnabled = i >= 0;
    }

    private void UpdateKindUi()
    {
        if (HintText is null) return; // InitializeComponent sırasında.
        RuleKind kind = SelectedKind;
        ValueBox.Visibility = kind == RuleKind.Category ? Visibility.Collapsed : Visibility.Visible;
        CategoryBox.Visibility = kind == RuleKind.Category ? Visibility.Visible : Visibility.Collapsed;
        HintText.Text = kind switch
        {
            RuleKind.Extension => "Örnek: .pdf, .docx  (virgül veya boşlukla ayırın; nokta isteğe bağlı)",
            RuleKind.NameContains => "Örnek: fatura, makbuz  (virgülle ayırın; büyük/küçük harf fark etmez)",
            _ => "Klasörler, kısayollar (.lnk/.url) veya uzantısına göre görsel, belge, video, müzik, arşiv, program.",
        };
    }

    private void KindBox_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateKindUi();

    private void RuleList_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateButtons();

    private void Add_Click(object sender, RoutedEventArgs e) => AddRule();

    private void ValueBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        AddRule(); // Enter: kuralı ekle (pencereyi Kaydet'le kapatma).
        e.Handled = true;
    }

    private void AddRule()
    {
        RuleKind kind = SelectedKind;
        string value = kind switch
        {
            RuleKind.Category => (CategoryBox.SelectedItem as ComboBoxItem)?.Tag as string ?? string.Empty,
            RuleKind.Extension => SortRuleEngine.NormalizeExtensions(ValueBox.Text),
            _ => string.Join(", ", ValueBox.Text.Split(new[] { ',', ';' },
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)),
        };

        if (string.IsNullOrWhiteSpace(value))
        {
            ValueBox.Focus();
            return;
        }

        _rules.Add(new SortRule { Kind = kind, Value = value });
        ValueBox.Clear();
        RefreshList(_rules.Count - 1);
        ValueBox.Focus();
    }

    private void Up_Click(object sender, RoutedEventArgs e) => Move(-1);

    private void Down_Click(object sender, RoutedEventArgs e) => Move(+1);

    private void Move(int delta)
    {
        int i = RuleList.SelectedIndex;
        int j = i + delta;
        if (i < 0 || j < 0 || j >= _rules.Count) return;
        (_rules[i], _rules[j]) = (_rules[j], _rules[i]);
        RefreshList(j);
    }

    private void Remove_Click(object sender, RoutedEventArgs e) => RemoveSelected();

    private void RuleList_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Delete)
        {
            RemoveSelected();
            e.Handled = true;
        }
    }

    private void RemoveSelected()
    {
        int i = RuleList.SelectedIndex;
        if (i < 0) return;
        _rules.RemoveAt(i);
        RefreshList(Math.Min(i, _rules.Count - 1));
    }

    private void Save_Click(object sender, RoutedEventArgs e) => Finish(applyNow: false);

    private void SaveApply_Click(object sender, RoutedEventArgs e) => Finish(applyNow: true);

    private void Finish(bool applyNow)
    {
        // Yazılıp "Ekle"ye basılmamış değer kaybolmasın.
        if (SelectedKind != RuleKind.Category && !string.IsNullOrWhiteSpace(ValueBox.Text))
            AddRule();

        ApplyNow = applyNow;
        DialogResult = true;
    }
}

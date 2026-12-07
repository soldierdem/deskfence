using System.IO;
using System.Windows;

namespace DeskFence.Views;

/// <summary>
/// Kutular masaüstü katmanına sabitli olduğundan diyalog sahibi olarak kullanılamaz (sahip penceresi en
/// alta zorlanır, diyalog diğer pencerelerin arkasında kalabilir). Diyaloglar, kutunun konumunda açılan
/// görünmez, geçici bir sahip pencereye bağlanır: önde, etkin ve kutunun yanında açılırlar.
/// </summary>
internal static class DialogHost
{
    /// <summary>Geçici sahip pencereyle bir modal diyalog çalıştırır.</summary>
    public static T Run<T>(Window? near, Func<Window, T> show)
    {
        var host = new Window
        {
            Title = "DeskFence",
            Width = 1,
            Height = 1,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            AllowsTransparency = true,
            Background = System.Windows.Media.Brushes.Transparent,
            Opacity = 0,
            ShowInTaskbar = false,
            ShowActivated = true,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = near is null ? SystemParameters.WorkArea.Left + SystemParameters.WorkArea.Width / 2 : near.Left + near.ActualWidth / 2,
            Top = near is null ? SystemParameters.WorkArea.Top + SystemParameters.WorkArea.Height / 3 : near.Top + 40,
        };

        host.Show();
        host.Activate();
        try
        {
            return show(host);
        }
        finally
        {
            host.Close();
        }
    }

    /// <summary>Klasör seçtirir; vazgeçilirse null.</summary>
    public static string? PickFolder(Window? near, string title, string? initialFolder)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = title,
            Multiselect = false,
        };
        if (!string.IsNullOrEmpty(initialFolder) && Directory.Exists(initialFolder))
            dialog.InitialDirectory = initialFolder;

        return Run(near, host => dialog.ShowDialog(host) == true ? dialog.FolderName : null);
    }

    /// <summary>Tek satırlık metin girişi diyalogu (ör. sayfa adı); vazgeçilirse null.</summary>
    public static string? PromptText(Window? near, string title, string prompt, string initialText)
    {
        return Run(near, host =>
        {
            var win = new Window
            {
                Title = title,
                Width = 340,
                SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                Owner = host,
                ShowInTaskbar = false,
                FontFamily = new System.Windows.Media.FontFamily("Segoe UI Variable Text, Segoe UI"),
                FontSize = 13,
                Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFA, 0xFA, 0xFA)),
            };

            var input = new System.Windows.Controls.TextBox
            {
                Text = initialText,
                MaxLength = 60,
                Padding = new Thickness(6, 4, 6, 4),
                Margin = new Thickness(0, 6, 0, 14),
            };
            var ok = new System.Windows.Controls.Button
            {
                Content = "Tamam",
                IsDefault = true,
                MinWidth = 80,
                Padding = new Thickness(12, 4, 12, 4),
            };
            var cancel = new System.Windows.Controls.Button
            {
                Content = "Vazgeç",
                IsCancel = true,
                MinWidth = 80,
                Padding = new Thickness(12, 4, 12, 4),
                Margin = new Thickness(8, 0, 0, 0),
            };
            ok.Click += (_, _) => win.DialogResult = true;

            var buttons = new System.Windows.Controls.StackPanel
            {
                Orientation = System.Windows.Controls.Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
            };
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);

            var panel = new System.Windows.Controls.StackPanel { Margin = new Thickness(16) };
            panel.Children.Add(new System.Windows.Controls.TextBlock { Text = prompt });
            panel.Children.Add(input);
            panel.Children.Add(buttons);
            win.Content = panel;

            win.Loaded += (_, _) =>
            {
                input.Focus();
                input.SelectAll();
            };

            return win.ShowDialog() == true ? input.Text.Trim() : null;
        });
    }
}

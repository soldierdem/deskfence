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
}

using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using EZLogin.Core.Updates;

namespace EZLogin.Gui;

public partial class AboutDialog : Window
{
    private const string RepoUrl = "https://github.com/NGR-Devs/EZLogin";

    public AboutDialog()
    {
        InitializeComponent();
        Version ver = GitHubUpdateService.GetCurrentVersion();
        TxtVersion.Text = $"v{ver.Major}.{ver.Minor}.{ver.Build}";
    }

    private void BtnGitHub_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _ = Process.Start(new ProcessStartInfo(RepoUrl) { UseShellExecute = true });
        }
        catch
        {
            // Ignore shell launch failures.
        }
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Escape or Key.Enter)
        {
            Close();
            e.Handled = true;
        }
    }
}

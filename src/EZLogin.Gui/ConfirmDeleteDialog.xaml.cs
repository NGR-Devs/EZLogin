using System.Windows;
using System.Windows.Input;

namespace EZLogin.Gui;

public partial class ConfirmDeleteDialog : Window
{
    public ConfirmDeleteDialog(int count)
    {
        InitializeComponent();
        TxtMessage.Text = count == 1
            ? "Are you sure you want to delete the selected account?"
            : $"Are you sure you want to delete the {count} selected accounts?";
    }

    private void BtnConfirm_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }

    private void BtnCancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            DialogResult = false;
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            DialogResult = true;
            e.Handled = true;
        }
    }
}

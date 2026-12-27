using System.Windows;
using System.Windows.Input;

namespace EZLogin.Gui;

public partial class AccountDialog : Window
{
    private readonly bool _isEditMode;

    public AccountDialog(string? existingUsername = null, string? existingPassword = null, string? existingNickname = null)
    {
        InitializeComponent();

        _isEditMode = existingUsername is not null;
        TxtTitle.Text = _isEditMode ? "EDIT NICKNAME" : "ADD ACCOUNT";
        BtnSave.Content = _isEditMode ? "Update" : "Add";

        TxtUsername.Text = existingUsername ?? string.Empty;
        TxtNickname.Text = existingNickname ?? string.Empty;
        PwdPassword.Password = existingPassword ?? string.Empty;
        TxtPasswordVisible.Text = existingPassword ?? string.Empty;

        if (_isEditMode)
        {
            TxtUsername.IsReadOnly = true;
            TxtUsername.Opacity = 0.6;
            PwdPassword.IsEnabled = false;
            PwdPassword.Opacity = 0.6;
            TxtPasswordVisible.IsEnabled = false;
            ChkRevealPassword.IsEnabled = false;
        }

        Loaded += (_, _) =>
        {
            if (_isEditMode)
            {
                TxtNickname.Focus();
                TxtNickname.SelectAll();
            }
            else
            {
                TxtUsername.Focus();
                TxtUsername.SelectAll();
            }
        };
    }

    public string AccountUsername { get; private set; } = string.Empty;

    public string AccountNickname { get; private set; } = string.Empty;

    public string AccountPassword { get; private set; } = string.Empty;

    private void ChkRevealPassword_Changed(object sender, RoutedEventArgs e)
    {
        if (ChkRevealPassword.IsChecked == true)
        {
            TxtPasswordVisible.Text = PwdPassword.Password;
            PwdPassword.Visibility = Visibility.Collapsed;
            TxtPasswordVisible.Visibility = Visibility.Visible;
            TxtPasswordVisible.Focus();
            TxtPasswordVisible.CaretIndex = TxtPasswordVisible.Text.Length;
        }
        else
        {
            PwdPassword.Password = TxtPasswordVisible.Text;
            TxtPasswordVisible.Visibility = Visibility.Collapsed;
            PwdPassword.Visibility = Visibility.Visible;
            PwdPassword.Focus();
        }
    }

    private void BtnSave_Click(object sender, RoutedEventArgs e)
    {
        AccountNickname = TxtNickname.Text.Trim();
        if (_isEditMode)
        {
            AccountUsername = TxtUsername.Text;
            AccountPassword = PwdPassword.Password;
            DialogResult = true;
            return;
        }

        string username = TxtUsername.Text.Trim();
        string nickname = TxtNickname.Text.Trim();
        string password = ChkRevealPassword.IsChecked == true
            ? TxtPasswordVisible.Text
            : PwdPassword.Password;

        if (string.IsNullOrWhiteSpace(username))
        {
            ShowError("Please enter an account ID.");
            TxtUsername.Focus();
            return;
        }

        if (string.IsNullOrEmpty(password))
        {
            ShowError("Please enter a password.");
            if (ChkRevealPassword.IsChecked == true)
            {
                TxtPasswordVisible.Focus();
            }
            else
            {
                PwdPassword.Focus();
            }

            return;
        }

        AccountUsername = username;
        AccountNickname = nickname;
        AccountPassword = password;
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
            BtnSave_Click(sender, new RoutedEventArgs());
            e.Handled = true;
        }
    }

    private void ShowError(string message)
    {
        TxtError.Text = message;
        TxtError.Visibility = Visibility.Visible;
    }
}

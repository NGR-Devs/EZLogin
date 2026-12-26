using System.ComponentModel;
using System.Runtime.CompilerServices;
using EZLogin.Core.Models;

namespace EZLogin.Gui.ViewModels;

public sealed class AccountRowViewModel : INotifyPropertyChanged
{
    private string _username;
    private string _password;
    private string _nickname;
    private bool _isSelected;
    private AccountButtonState _state;

    public AccountRowViewModel(AccountEntry entry)
    {
        Id = string.IsNullOrWhiteSpace(entry.Id) ? Guid.NewGuid().ToString("N") : entry.Id;
        _username = entry.Username ?? string.Empty;
        _password = entry.Password ?? string.Empty;
        _nickname = entry.Nickname?.Trim() ?? string.Empty;
        _state = AccountButtonState.Login;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Id { get; }

    public string Username
    {
        get => _username;
        set
        {
            if (_username != value)
            {
                _username = value;
                OnPropertyChanged();
            }
        }
    }

    public string Password
    {
        get => _password;
        set
        {
            if (_password != value)
            {
                _password = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(MaskedPassword));
            }
        }
    }

    public string Nickname
    {
        get => _nickname;
        set
        {
            string normalized = value?.Trim() ?? string.Empty;
            if (_nickname != normalized)
            {
                _nickname = normalized;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasNickname));
            }
        }
    }

    public bool HasNickname => !string.IsNullOrWhiteSpace(_nickname);

    public string MaskedPassword => "••••••••••";

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected != value)
            {
                _isSelected = value;
                OnPropertyChanged();
            }
        }
    }

    public AccountButtonState State
    {
        get => _state;
        set
        {
            if (_state != value)
            {
                _state = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ButtonLabel));
            }
        }
    }

    public string ButtonLabel => State switch
    {
        AccountButtonState.Done => "Done",
        AccountButtonState.InProgress => "Wait...",
        _ => "Login"
    };

    public AccountEntry ToEntry()
    {
        return new AccountEntry
        {
            Id = Id,
            Username = Username,
            Password = Password,
            Nickname = Nickname
        };
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}

using EZLogin.Core.Models;

namespace EZLogin.Core.Services;

public enum AccountClickAction
{
    StartLogin,
    ResetDoneToLogin,
    CancelInProgress
}

public sealed record AccountClickTransition(AccountClickAction Action, string? ResetAccountId);

public sealed class AccountButtonStateMachine
{
    private readonly Dictionary<string, AccountButtonState> _states = new(StringComparer.Ordinal);

    public AccountButtonState GetState(string accountId)
    {
        return _states.TryGetValue(accountId, out AccountButtonState state) ? state : AccountButtonState.Login;
    }

    public string? ActiveOrDoneAccountId
    {
        get
        {
            foreach (KeyValuePair<string, AccountButtonState> kvp in _states)
            {
                if (kvp.Value is AccountButtonState.Done or AccountButtonState.InProgress)
                {
                    return kvp.Key;
                }
            }

            return null;
        }
    }

    public AccountClickTransition OnAccountButtonClicked(string accountId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);

        AccountButtonState current = GetState(accountId);
        if (current == AccountButtonState.Done)
        {
            _states[accountId] = AccountButtonState.Login;
            return new AccountClickTransition(AccountClickAction.ResetDoneToLogin, accountId);
        }

        if (current == AccountButtonState.InProgress)
        {
            _states[accountId] = AccountButtonState.Login;
            return new AccountClickTransition(AccountClickAction.CancelInProgress, accountId);
        }

        string? previousId = null;
        foreach (string key in _states.Keys.ToList())
        {
            if (key != accountId && _states[key] != AccountButtonState.Login)
            {
                previousId ??= key;
                _states[key] = AccountButtonState.Login;
            }
        }

        _states[accountId] = AccountButtonState.InProgress;
        return new AccountClickTransition(AccountClickAction.StartLogin, previousId);
    }

    public void MarkLoginSucceeded(string accountId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);

        foreach (string key in _states.Keys.ToList())
        {
            _states[key] = AccountButtonState.Login;
        }

        _states[accountId] = AccountButtonState.Done;
    }

    public void MarkLoginAbortedOrFailed(string accountId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        _states[accountId] = AccountButtonState.Login;
    }

    public void ResetAll()
    {
        foreach (string key in _states.Keys.ToList())
        {
            _states[key] = AccountButtonState.Login;
        }
    }

    public void RemoveAccounts(IEnumerable<string> accountIds)
    {
        ArgumentNullException.ThrowIfNull(accountIds);

        foreach (string id in accountIds)
        {
            _ = _states.Remove(id);
        }
    }
}

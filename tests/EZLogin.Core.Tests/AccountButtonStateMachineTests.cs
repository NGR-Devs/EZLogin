using EZLogin.Core.Models;
using EZLogin.Core.Services;

namespace EZLogin.Core.Tests;

public sealed class AccountButtonStateMachineTests
{
    [Fact]
    public void FullLifecycle_LoginToDone_ThenClickDoneResetsToLogin()
    {
        var sm = new AccountButtonStateMachine();

        AccountClickTransition start = sm.OnAccountButtonClicked("acc1");
        Assert.Equal(AccountClickAction.StartLogin, start.Action);
        Assert.Null(start.ResetAccountId);
        Assert.Equal(AccountButtonState.InProgress, sm.GetState("acc1"));

        sm.MarkLoginSucceeded("acc1");
        Assert.Equal(AccountButtonState.Done, sm.GetState("acc1"));

        AccountClickTransition reset = sm.OnAccountButtonClicked("acc1");
        Assert.Equal(AccountClickAction.ResetDoneToLogin, reset.Action);
        Assert.Equal("acc1", reset.ResetAccountId);
        Assert.Equal(AccountButtonState.Login, sm.GetState("acc1"));
    }

    [Fact]
    public void ClickingSecondAccount_ResetsFirstDoneAccountToLogin()
    {
        var sm = new AccountButtonStateMachine();
        _ = sm.OnAccountButtonClicked("acc1");
        sm.MarkLoginSucceeded("acc1");
        Assert.Equal(AccountButtonState.Done, sm.GetState("acc1"));

        AccountClickTransition startSecond = sm.OnAccountButtonClicked("acc2");
        Assert.Equal(AccountClickAction.StartLogin, startSecond.Action);
        Assert.Equal("acc1", startSecond.ResetAccountId);
        Assert.Equal(AccountButtonState.Login, sm.GetState("acc1"));
        Assert.Equal(AccountButtonState.InProgress, sm.GetState("acc2"));
    }

    [Fact]
    public void ClickingInProgressAccount_CancelsAndResetsToLogin()
    {
        var sm = new AccountButtonStateMachine();
        _ = sm.OnAccountButtonClicked("acc1");

        AccountClickTransition cancel = sm.OnAccountButtonClicked("acc1");
        Assert.Equal(AccountClickAction.CancelInProgress, cancel.Action);
        Assert.Equal(AccountButtonState.Login, sm.GetState("acc1"));
    }

    [Fact]
    public void FailureOrRemove_ResetsCleanly()
    {
        var sm = new AccountButtonStateMachine();
        _ = sm.OnAccountButtonClicked("acc1");
        sm.MarkLoginAbortedOrFailed("acc1");
        Assert.Equal(AccountButtonState.Login, sm.GetState("acc1"));

        sm.MarkLoginSucceeded("acc1");
        sm.RemoveAccounts(["acc1"]);
        Assert.Null(sm.ActiveOrDoneAccountId);
    }
}

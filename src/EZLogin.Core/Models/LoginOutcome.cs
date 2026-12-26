namespace EZLogin.Core.Models;

public enum LoginOutcome
{
    Succeeded,
    Cancelled,
    SafetyStopped,
    TimedOut,
    Error
}

public sealed record LoginRunResult(
    LoginOutcome Outcome,
    string Message,
    OrangeErrorResult? ErrorDetail = null);

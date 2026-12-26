namespace EZLogin.Core.Models;

public enum LoginEngineState
{
    Paused,
    WaitingForGame,
    FocusingGame,
    DetectingFields,
    TypingCredentials,
    Verifying,
    StoppedForSafety
}

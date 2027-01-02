using System.Diagnostics;
using EZLogin.Core.Abstractions;
using EZLogin.Core.Configuration;
using EZLogin.Core.Models;

namespace EZLogin.Core.Services;

public sealed class LoginAutomationEngine
{
    private readonly IWin32WindowService _windowService;
    private readonly IWin32InputService _inputService;
    private readonly IWin32ScreenService _screenService;
    private readonly ITextOcrService? _ocrService;
    private readonly ISleepProvider _sleepProvider;

    public LoginAutomationEngine(
        IWin32WindowService windowService,
        IWin32InputService inputService,
        IWin32ScreenService screenService,
        ISleepProvider sleepProvider,
        ITextOcrService? ocrService = null)
    {
        _windowService = windowService ?? throw new ArgumentNullException(nameof(windowService));
        _inputService = inputService ?? throw new ArgumentNullException(nameof(inputService));
        _screenService = screenService ?? throw new ArgumentNullException(nameof(screenService));
        _sleepProvider = sleepProvider ?? throw new ArgumentNullException(nameof(sleepProvider));
        _ocrService = ocrService;
    }

    public event Action<LoginEngineState, string>? StateChanged;

    public event Action? RequestEnsureTopMost;

    public LoginRunResult RunLogin(
        AccountEntry account,
        AppConfig config,
        IntPtr preferredGameHwnd,
        string? acknowledgedErrorSignature,
        CancellationToken cancellationToken,
        Action<Rect2D>? ensureNotObstructing = null)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(config);

        try
        {
            if (ShouldAbort(cancellationToken))
            {
                return CancelResult();
            }

            // 1. Acquire / optionally focus the game window.
            IntPtr gameHwnd = IntPtr.Zero;
            if (config.AutoFocusGame
                && _windowService.TryFindGameWindow(
                    config.GameWindowTitleKeywords,
                    config.GameProcessNames,
                    preferredGameHwnd,
                    out IntPtr foundHwnd,
                    out _))
            {
                ReportState(LoginEngineState.FocusingGame, "Focusing game window...");
                _ = _windowService.TryFocusWindow(foundHwnd);
                RequestEnsureTopMost?.Invoke();

                var focusWatch = Stopwatch.StartNew();
                while (focusWatch.ElapsedMilliseconds < 600)
                {
                    if (ShouldAbort(cancellationToken))
                    {
                        return CancelResult();
                    }

                    if (_windowService.GetForegroundWindowHandle() == foundHwnd)
                    {
                        gameHwnd = foundHwnd;
                        break;
                    }

                    if (!_sleepProvider.Sleep(50, cancellationToken))
                    {
                        return CancelResult();
                    }
                }
            }

            if (gameHwnd == IntPtr.Zero)
            {
                ReportState(LoginEngineState.WaitingForGame, "Waiting for game window focus...");
                while (true)
                {
                    if (ShouldAbort(cancellationToken))
                    {
                        return CancelResult();
                    }

                    IntPtr fg = _windowService.GetForegroundWindowHandle();
                    if (fg != IntPtr.Zero
                        && _windowService.IsWindowLikelyGame(
                            fg,
                            config.GameWindowTitleKeywords,
                            config.GameProcessNames,
                            allowAnyNonShellFallback: true)
                        && _windowService.TryGetWindowClientBounds(fg, out Rect2D fgBounds))
                    {
                        ScreenFrame? probe = _screenService.CaptureRegion(fgBounds);
                        if (LoginScreenDetector.Detect(probe).IsDetected)
                        {
                            gameHwnd = fg;
                            break;
                        }
                    }

                    if (!_sleepProvider.Sleep(60, cancellationToken))
                    {
                        return CancelResult();
                    }
                }
            }

            // 2. Detect ID & PW fields. If the login box is not visible, alternate Tab and Esc
            //    to summon the login dialog and its buttons.
            ReportState(LoginEngineState.DetectingFields, "Detecting login fields...");
            var detectWatch = Stopwatch.StartNew();
            LoginDetectionResult detection = LoginDetectionResult.NotDetected;
            ScreenFrame? loginFrame = null;
            int undetectedPolls = 0;
            int revealAttempts = 0;
            int[] revealPollThresholds = [3, 8, 14, 20];

            while (detectWatch.ElapsedMilliseconds <= config.FieldDetectTimeoutMs)
            {
                if (ShouldAbort(cancellationToken))
                {
                    return CancelResult();
                }

                if (_windowService.GetForegroundWindowHandle() != gameHwnd)
                {
                    ReportState(LoginEngineState.Paused, "Game lost focus during field detection.");
                    return new LoginRunResult(LoginOutcome.Cancelled, "Game window lost focus.");
                }

                if (!_windowService.TryGetWindowClientBounds(gameHwnd, out Rect2D bounds))
                {
                    if (!_sleepProvider.Sleep(100, cancellationToken))
                    {
                        return CancelResult();
                    }

                    continue;
                }

                loginFrame = _screenService.CaptureRegion(bounds);
                detection = LoginScreenDetector.Detect(loginFrame);
                if (detection.IsDetected)
                {
                    break;
                }

                undetectedPolls++;
                if (revealAttempts < revealPollThresholds.Length
                    && undetectedPolls == revealPollThresholds[revealAttempts])
                {
                    bool useEscape = revealAttempts % 2 == 0;
                    revealAttempts++;

                    if (useEscape)
                    {
                        ReportState(LoginEngineState.DetectingFields, "Login box not visible, pressing Esc...");
                        _inputService.PressEscape();
                    }
                    else
                    {
                        ReportState(LoginEngineState.DetectingFields, "Login box not visible, pressing Tab...");
                        _inputService.PressTab();
                    }

                    if (!_sleepProvider.Sleep(150, cancellationToken))
                    {
                        return CancelResult();
                    }

                    continue;
                }

                if (!_sleepProvider.Sleep(100, cancellationToken))
                {
                    return CancelResult();
                }
            }

            if (!detection.IsDetected || loginFrame is null)
            {
                ReportState(LoginEngineState.Paused, "Could not detect ID/PW fields.");
                return new LoginRunResult(LoginOutcome.TimedOut, "Login fields not detected.");
            }

            if (ensureNotObstructing is not null)
            {
                ensureNotObstructing(detection.FieldsUnion);
                RequestEnsureTopMost?.Invoke();
            }

            // 3. Pre-type safety check for existing orange error message.
            OrangeErrorResult preError = OrangeErrorDetector.DetectWithOcr(loginFrame, _ocrService);
            if (IsBlockingError(preError, acknowledgedErrorSignature))
            {
                return StopForSafety(preError);
            }

            // 4. Give the game window at least 1 second after focus to settle before touching inputs.
            if (!EnsureStillFocused(gameHwnd, out string focusLostId))
            {
                ReportState(LoginEngineState.Paused, focusLostId);
                return new LoginRunResult(LoginOutcome.Cancelled, focusLostId);
            }

            ReportState(LoginEngineState.TypingCredentials, "Waiting for game input to settle...");
            if (!_sleepProvider.Sleep(1000, cancellationToken))
            {
                return CancelResult();
            }

            Func<bool> abortCheck = () => ShouldAbort(cancellationToken) || _windowService.GetForegroundWindowHandle() != gameHwnd;
            if (abortCheck())
            {
                return HandleMidAbort(cancellationToken);
            }

            // Detect which field (ID or PW) currently has the caret. If neither does, press Tab
            // (and fall back to clicking) until the caret appears in either field.
            bool idFilled = false;
            bool pwFilled = false;

            string? activeField = LocateOrActivateCaretField(gameHwnd, detection, preferredField: "ID", abortCheck, cancellationToken);
            if (activeField is null)
            {
                if (ShouldAbort(cancellationToken))
                {
                    return CancelResult();
                }

                ReportState(LoginEngineState.Paused, "Text caret not detected in ID or PW field.");
                return new LoginRunResult(LoginOutcome.Error, "Text caret not detected in ID or PW field. Nothing was typed.");
            }

            // Fill whichever field has the caret first, then fill the remaining field.
            for (int pass = 0; pass < 2; pass++)
            {
                if (pass == 1)
                {
                    // Mid-check orange error before filling the second field.
                    if (_windowService.TryGetWindowClientBounds(gameHwnd, out Rect2D midBounds))
                    {
                        ScreenFrame? midFrame = _screenService.CaptureRegion(midBounds);
                        OrangeErrorResult midError = OrangeErrorDetector.DetectVisual(midFrame);
                        if (IsBlockingError(midError, acknowledgedErrorSignature))
                        {
                            return StopForSafety(midError);
                        }
                    }

                    string targetField = idFilled ? "PW" : "ID";
                    activeField = SwitchToFieldWithCaret(gameHwnd, detection, targetField, config.UseTabToSwitchFields, abortCheck, cancellationToken);
                    if (activeField is null)
                    {
                        if (ShouldAbort(cancellationToken))
                        {
                            return CancelResult();
                        }

                        ReportState(LoginEngineState.Paused, $"Text caret not detected in {targetField} field.");
                        return new LoginRunResult(LoginOutcome.Error, $"Text caret not detected in {targetField} field.");
                    }
                }

                bool fillingId = activeField == "ID" && !idFilled;
                string label = fillingId ? "ID" : "password";
                string value = fillingId ? account.Username : account.Password;

                ReportState(LoginEngineState.TypingCredentials, $"Typing {label} for {account.Username}...");
                _inputService.ClearTextField(gameHwnd, abortCheck);
                if (abortCheck())
                {
                    return HandleMidAbort(cancellationToken);
                }

                _inputService.TypeText(gameHwnd, value, config.TypingDelayMs, abortCheck);
                if (abortCheck())
                {
                    return HandleMidAbort(cancellationToken);
                }

                if (fillingId)
                {
                    idFilled = true;
                }
                else
                {
                    pwFilled = true;
                }

                if (!_sleepProvider.Sleep(250, cancellationToken))
                {
                    return CancelResult();
                }
            }

            if (!idFilled || !pwFilled)
            {
                ReportState(LoginEngineState.Paused, "Could not fill both ID and PW fields.");
                return new LoginRunResult(LoginOutcome.Error, "Could not fill both ID and PW fields.");
            }

            // 6. Submit via Connect button click or Enter key.
            if (!EnsureStillFocused(gameHwnd, out string focusLostSubmit))
            {
                ReportState(LoginEngineState.Paused, focusLostSubmit);
                return new LoginRunResult(LoginOutcome.Cancelled, focusLostSubmit);
            }

            if (config.UseConnectButtonToSubmit)
            {
                _inputService.LeftClick(detection.ConnectButtonClickPoint);
            }
            else
            {
                _inputService.PressEnter();
            }

            RequestEnsureTopMost?.Invoke();

            // 7. Post-submit verification: if login fades out or leaves the login screen, mark Done
            //    immediately WITHOUT triggering Safety Stop.
            ReportState(LoginEngineState.Verifying, "Waiting for login screen to fade out...");
            double baselineLum = LoginScreenDetector.ComputeSceneMeanLuminance(loginFrame);
            var verifyWatch = Stopwatch.StartNew();
            int verifyLimitMs = Math.Max(1000, config.PostSubmitVerifyMs);
            int loginGoneStreak = 0;
            bool didMidOcr = false;

            while (verifyWatch.ElapsedMilliseconds < verifyLimitMs)
            {
                if (ShouldAbort(cancellationToken))
                {
                    return CancelResult();
                }

                if (!_sleepProvider.Sleep(120, cancellationToken))
                {
                    return CancelResult();
                }

                if (!_windowService.TryGetWindowClientBounds(gameHwnd, out Rect2D verifyBounds))
                {
                    ReportState(LoginEngineState.Paused, "Game window closed or unavailable.");
                    return new LoginRunResult(LoginOutcome.Cancelled, "Game window closed before login faded out.");
                }

                ScreenFrame? verifyFrame = _screenService.CaptureRegion(verifyBounds);
                if (verifyFrame is null)
                {
                    continue;
                }

                double currentLum = LoginScreenDetector.ComputeSceneMeanLuminance(verifyFrame);
                bool fadedDark = currentLum <= 28.0 || (baselineLum >= 50.0 && currentLum <= baselineLum * 0.35);
                if (fadedDark)
                {
                    ReportState(LoginEngineState.Paused, $"Login succeeded (fade-out) for {account.Username}.");
                    return new LoginRunResult(LoginOutcome.Succeeded, $"Login completed for {account.Username}.");
                }

                bool loginStillVisible = LoginScreenDetector.Detect(verifyFrame).IsDetected;
                if (!loginStillVisible)
                {
                    loginGoneStreak++;
                    if (loginGoneStreak >= 2)
                    {
                        ReportState(LoginEngineState.Paused, $"Login succeeded for {account.Username}.");
                        return new LoginRunResult(LoginOutcome.Succeeded, $"Login completed for {account.Username}.");
                    }

                    continue;
                }

                loginGoneStreak = 0;

                bool isFinalWindow = verifyWatch.ElapsedMilliseconds >= verifyLimitMs - 200;
                bool runOcr = isFinalWindow || (!didMidOcr && verifyWatch.ElapsedMilliseconds >= 1200);
                if (runOcr && !isFinalWindow)
                {
                    didMidOcr = true;
                }

                OrangeErrorResult postError = OrangeErrorDetector.DetectWithOcr(verifyFrame, _ocrService, forceOcr: runOcr);
                if (postError.Detected)
                {
                    return StopForSafety(postError);
                }
            }

            ReportState(LoginEngineState.Paused, "Login screen did not fade out.");
            return new LoginRunResult(LoginOutcome.TimedOut, "Login screen did not fade out before timeout.");
        }
        catch (OperationCanceledException)
        {
            return CancelResult();
        }
        catch (Exception ex)
        {
            ReportState(LoginEngineState.Paused, $"Login error: {ex.Message}");
            return new LoginRunResult(LoginOutcome.Error, ex.Message);
        }
    }

    private static bool IsBlockingError(OrangeErrorResult result, string? acknowledgedSignature)
    {
        if (!result.Detected)
        {
            return false;
        }

        if (string.IsNullOrEmpty(acknowledgedSignature))
        {
            return true;
        }

        return !string.Equals(result.SignatureHash, acknowledgedSignature, StringComparison.Ordinal);
    }

    private LoginRunResult StopForSafety(OrangeErrorResult error)
    {
        string detail = string.IsNullOrWhiteSpace(error.Reason)
            ? "Orange error message detected."
            : error.Reason;

        ReportState(LoginEngineState.StoppedForSafety, $"Stopped for safety: {detail}");
        return new LoginRunResult(LoginOutcome.SafetyStopped, detail, error);
    }

    private LoginRunResult CancelResult()
    {
        ReportState(LoginEngineState.Paused, "Cancelled.");
        return new LoginRunResult(LoginOutcome.Cancelled, "Login cancelled.");
    }

    private LoginRunResult HandleMidAbort(CancellationToken cancellationToken)
    {
        if (ShouldAbort(cancellationToken))
        {
            return CancelResult();
        }

        ReportState(LoginEngineState.Paused, "Game lost focus.");
        return new LoginRunResult(LoginOutcome.Cancelled, "Game window lost focus.");
    }

    private bool EnsureStillFocused(IntPtr gameHwnd, out string message)
    {
        if (_windowService.GetForegroundWindowHandle() != gameHwnd)
        {
            message = "Game window lost focus.";
            return false;
        }

        message = string.Empty;
        return true;
    }

    private string? LocateOrActivateCaretField(
        IntPtr gameHwnd,
        LoginDetectionResult detection,
        string preferredField,
        Func<bool> abortCheck,
        CancellationToken cancellationToken)
    {
        // 1. Check if either field already has the caret right now.
        string? existing = WaitForCaretInEitherField(gameHwnd, detection, timeoutMs: 650, cancellationToken);
        if (existing is not null)
        {
            return existing;
        }

        // 2. Press Tab up to 3 times to summon the caret into ID or PW.
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (abortCheck())
            {
                return null;
            }

            _inputService.PressTab();
            string? afterTab = WaitForCaretInEitherField(gameHwnd, detection, timeoutMs: 700, cancellationToken);
            if (afterTab is not null)
            {
                return afterTab;
            }
        }

        // 3. Fallback: explicitly click the preferred field and wait for caret.
        if (abortCheck())
        {
            return null;
        }

        Point2D clickPoint = preferredField == "PW" ? detection.PasswordClickPoint : detection.IdClickPoint;
        _inputService.LeftClick(clickPoint);
        return WaitForCaretInEitherField(gameHwnd, detection, timeoutMs: 1200, cancellationToken);
    }

    private string? SwitchToFieldWithCaret(
        IntPtr gameHwnd,
        LoginDetectionResult detection,
        string targetField,
        bool useTabFirst,
        Func<bool> abortCheck,
        CancellationToken cancellationToken)
    {
        Rect2D targetRect = targetField == "PW" ? detection.PasswordFieldRect : detection.IdFieldRect;
        Point2D targetClick = targetField == "PW" ? detection.PasswordClickPoint : detection.IdClickPoint;

        if (WaitForCaretInField(gameHwnd, targetRect, timeoutMs: 250, cancellationToken))
        {
            return targetField;
        }

        if (useTabFirst)
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (abortCheck())
                {
                    return null;
                }

                ReportState(LoginEngineState.TypingCredentials, $"Switching to {targetField} field (Tab)...");
                _inputService.PressTab();
                if (WaitForCaretInField(gameHwnd, targetRect, timeoutMs: 850, cancellationToken))
                {
                    return targetField;
                }
            }
        }

        if (abortCheck())
        {
            return null;
        }

        ReportState(LoginEngineState.TypingCredentials, $"Clicking {targetField} field...");
        _inputService.LeftClick(targetClick);
        return WaitForCaretInField(gameHwnd, targetRect, timeoutMs: 1200, cancellationToken) ? targetField : null;
    }

    private string? WaitForCaretInEitherField(
        IntPtr gameHwnd,
        LoginDetectionResult detection,
        int timeoutMs,
        CancellationToken cancellationToken)
    {
        var watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds <= timeoutMs)
        {
            if (ShouldAbort(cancellationToken) || _windowService.GetForegroundWindowHandle() != gameHwnd)
            {
                return null;
            }

            if (_windowService.TryGetWindowClientBounds(gameHwnd, out Rect2D bounds))
            {
                ScreenFrame? frame = _screenService.CaptureRegion(bounds);
                if (LoginScreenDetector.IsCaretPresentInField(frame, detection.IdFieldRect))
                {
                    return "ID";
                }

                if (LoginScreenDetector.IsCaretPresentInField(frame, detection.PasswordFieldRect))
                {
                    return "PW";
                }
            }

            if (!_sleepProvider.Sleep(60, cancellationToken))
            {
                return null;
            }
        }

        return null;
    }

    private bool WaitForCaretInField(IntPtr gameHwnd, Rect2D fieldScreenRect, int timeoutMs, CancellationToken cancellationToken)
    {
        var watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds <= timeoutMs)
        {
            if (ShouldAbort(cancellationToken) || _windowService.GetForegroundWindowHandle() != gameHwnd)
            {
                return false;
            }

            if (_windowService.TryGetWindowClientBounds(gameHwnd, out Rect2D bounds))
            {
                ScreenFrame? frame = _screenService.CaptureRegion(bounds);
                if (LoginScreenDetector.IsCaretPresentInField(frame, fieldScreenRect))
                {
                    return true;
                }
            }

            if (!_sleepProvider.Sleep(55, cancellationToken))
            {
                return false;
            }
        }

        return false;
    }

    private bool ShouldAbort(CancellationToken cancellationToken)
    {
        return cancellationToken.IsCancellationRequested || _inputService.IsEscapeKeyDown();
    }

    private void ReportState(LoginEngineState state, string message)
    {
        StateChanged?.Invoke(state, message);
    }
}

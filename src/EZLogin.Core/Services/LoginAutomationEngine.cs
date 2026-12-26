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

            // 2. Detect ID & PW fields.
            ReportState(LoginEngineState.DetectingFields, "Detecting login fields...");
            var detectWatch = Stopwatch.StartNew();
            LoginDetectionResult detection = LoginDetectionResult.NotDetected;
            ScreenFrame? loginFrame = null;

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

            // 4. Click ID field, verify caret is visible inside ID box, clear, and type username.
            if (!EnsureStillFocused(gameHwnd, out string focusLostId))
            {
                ReportState(LoginEngineState.Paused, focusLostId);
                return new LoginRunResult(LoginOutcome.Cancelled, focusLostId);
            }

            ReportState(LoginEngineState.TypingCredentials, $"Selecting ID field for {account.Username}...");
            Func<bool> abortCheck = () => ShouldAbort(cancellationToken) || _windowService.GetForegroundWindowHandle() != gameHwnd;

            _inputService.LeftClick(detection.IdClickPoint);
            if (abortCheck())
            {
                return HandleMidAbort(cancellationToken);
            }

            if (!WaitForCaretInField(gameHwnd, detection.IdFieldRect, timeoutMs: 1200, cancellationToken))
            {
                if (ShouldAbort(cancellationToken))
                {
                    return CancelResult();
                }

                ReportState(LoginEngineState.Paused, "Text caret not detected in ID field.");
                return new LoginRunResult(LoginOutcome.Error, "Text caret not detected in ID field. Nothing was typed.");
            }

            ReportState(LoginEngineState.TypingCredentials, $"Typing ID for {account.Username}...");
            _inputService.ClearTextField(gameHwnd, abortCheck);
            if (abortCheck())
            {
                return HandleMidAbort(cancellationToken);
            }

            _inputService.TypeText(gameHwnd, account.Username, config.TypingDelayMs, abortCheck);
            if (abortCheck())
            {
                return HandleMidAbort(cancellationToken);
            }

            // 5. Mid-check orange error before moving to password.
            if (_windowService.TryGetWindowClientBounds(gameHwnd, out Rect2D midBounds))
            {
                ScreenFrame? midFrame = _screenService.CaptureRegion(midBounds);
                OrangeErrorResult midError = OrangeErrorDetector.DetectVisual(midFrame);
                if (IsBlockingError(midError, acknowledgedErrorSignature))
                {
                    return StopForSafety(midError);
                }
            }

            if (!EnsureStillFocused(gameHwnd, out string focusLostPw))
            {
                ReportState(LoginEngineState.Paused, focusLostPw);
                return new LoginRunResult(LoginOutcome.Cancelled, focusLostPw);
            }

            // Switch to PW field via Tab (with automatic click fallback) or direct click, then verify caret.
            bool pwCaretVisible = false;
            if (config.UseTabToSwitchFields)
            {
                ReportState(LoginEngineState.TypingCredentials, "Switching to PW field (Tab)...");
                _inputService.PressTab();
                if (abortCheck())
                {
                    return HandleMidAbort(cancellationToken);
                }

                pwCaretVisible = WaitForCaretInField(gameHwnd, detection.PasswordFieldRect, timeoutMs: 900, cancellationToken);
            }

            if (!pwCaretVisible)
            {
                if (abortCheck())
                {
                    return HandleMidAbort(cancellationToken);
                }

                ReportState(LoginEngineState.TypingCredentials, "Clicking PW field...");
                _inputService.LeftClick(detection.PasswordClickPoint);
                if (abortCheck())
                {
                    return HandleMidAbort(cancellationToken);
                }

                pwCaretVisible = WaitForCaretInField(gameHwnd, detection.PasswordFieldRect, timeoutMs: 1200, cancellationToken);
            }

            if (!pwCaretVisible)
            {
                if (ShouldAbort(cancellationToken))
                {
                    return CancelResult();
                }

                ReportState(LoginEngineState.Paused, "Text caret not detected in PW field.");
                return new LoginRunResult(LoginOutcome.Error, "Text caret not detected in PW field. Password was not typed.");
            }

            ReportState(LoginEngineState.TypingCredentials, $"Typing password for {account.Username}...");
            _inputService.ClearTextField(gameHwnd, abortCheck);
            if (abortCheck())
            {
                return HandleMidAbort(cancellationToken);
            }

            _inputService.TypeText(gameHwnd, account.Password, config.TypingDelayMs, abortCheck);
            if (abortCheck())
            {
                return HandleMidAbort(cancellationToken);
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

            // 7. Post-submit verification: ONLY return Succeeded (Done) when the login screen actually fades out
            //    (turns dark before character select appears) or disappears cleanly without any orange error.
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
                    // Game window closed or lost: NOT a fade-out success.
                    ReportState(LoginEngineState.Paused, "Game window closed or unavailable.");
                    return new LoginRunResult(LoginOutcome.Cancelled, "Game window closed before login faded out.");
                }

                ScreenFrame? verifyFrame = _screenService.CaptureRegion(verifyBounds);
                if (verifyFrame is null)
                {
                    continue;
                }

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

                double currentLum = LoginScreenDetector.ComputeSceneMeanLuminance(verifyFrame);
                bool fadedDark = currentLum <= 28.0 || (baselineLum >= 50.0 && currentLum <= baselineLum * 0.35);
                if (fadedDark)
                {
                    ReportState(LoginEngineState.Paused, $"Login succeeded (fade-out) for {account.Username}.");
                    return new LoginRunResult(LoginOutcome.Succeeded, $"Login completed for {account.Username}.");
                }

                if (!LoginScreenDetector.Detect(verifyFrame).IsDetected)
                {
                    loginGoneStreak++;
                    if (loginGoneStreak >= 2)
                    {
                        ReportState(LoginEngineState.Paused, $"Login succeeded for {account.Username}.");
                        return new LoginRunResult(LoginOutcome.Succeeded, $"Login completed for {account.Username}.");
                    }
                }
                else
                {
                    loginGoneStreak = 0;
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

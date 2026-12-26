using EZLogin.Core.Abstractions;
using EZLogin.Core.Configuration;
using EZLogin.Core.Models;
using EZLogin.Core.Services;

namespace EZLogin.Core.Tests;

public sealed class LoginAutomationEngineTests
{
    private sealed class FakeWindowService : IWin32WindowService
    {
        public IntPtr ForegroundHwnd { get; set; }
        public IntPtr GameHwnd { get; set; } = new(12345);
        public bool GameWindowExists { get; set; } = true;
        public Rect2D GameBounds { get; set; } = new(0, 0, 1280, 720);
        public int FocusCalls { get; private set; }
        public bool AutoPromoteOnFocus { get; set; } = true;

        public IntPtr GetForegroundWindowHandle() => ForegroundHwnd;

        public bool TryGetWindowClientBounds(IntPtr hwnd, out Rect2D bounds)
        {
            bounds = GameBounds;
            return hwnd == GameHwnd;
        }

        public bool TryGetForegroundWindowBounds(out Rect2D bounds) => TryGetWindowClientBounds(ForegroundHwnd, out bounds);

        public bool IsForegroundWindowCurrentProcess() => false;

        public bool IsWindowLikelyGame(IntPtr hwnd, IReadOnlyList<string> titleKeywords, IReadOnlyList<string> processNames, bool allowAnyNonShellFallback)
            => hwnd == GameHwnd;

        public bool TryFindGameWindow(IReadOnlyList<string> titleKeywords, IReadOnlyList<string> processNames, IntPtr preferredHwnd, out IntPtr hwnd, out string title)
        {
            if (GameWindowExists)
            {
                hwnd = GameHwnd;
                title = "Origin Online | Genesis";
                return true;
            }

            hwnd = IntPtr.Zero;
            title = string.Empty;
            return false;
        }

        public bool TryFocusWindow(IntPtr hwnd)
        {
            FocusCalls++;
            if (AutoPromoteOnFocus)
            {
                ForegroundHwnd = hwnd;
            }

            return AutoPromoteOnFocus;
        }

        public void EnsureTopMostNoActivate(IntPtr hwnd)
        {
        }

        public Rect2D GetVirtualScreenBounds() => new(0, 0, 1920, 1080);

        public bool IsCurrentProcessElevated() => true;

        public void EnablePerMonitorDpiAwareness()
        {
        }
    }

    private sealed class FakeInputService : IWin32InputService
    {
        public List<Point2D> Clicks { get; } = [];
        public List<string> TypedTexts { get; } = [];
        public int ClearCalls { get; private set; }
        public int TabCalls { get; private set; }
        public int EscapeCalls { get; private set; }
        public int EnterCalls { get; private set; }
        public bool EscapeDown { get; set; }
        public Action<Point2D>? OnLeftClick { get; set; }
        public Action? OnTabPressed { get; set; }
        public Action? OnEscapePressed { get; set; }
        public Action? OnEnterPressed { get; set; }

        public void MoveMouse(Point2D targetScreenPoint)
        {
        }

        public void LeftClick(Point2D targetScreenPoint)
        {
            Clicks.Add(targetScreenPoint);
            OnLeftClick?.Invoke(targetScreenPoint);
        }

        public void ClearTextField(IntPtr targetHwnd, Func<bool>? shouldAbort = null) => ClearCalls++;

        public void TypeText(IntPtr targetHwnd, string text, int keyDelayMs, Func<bool>? shouldAbort = null) => TypedTexts.Add(text);

        public void PressTab()
        {
            TabCalls++;
            OnTabPressed?.Invoke();
        }

        public void PressEscape()
        {
            EscapeCalls++;
            OnEscapePressed?.Invoke();
        }

        public void PressEnter()
        {
            EnterCalls++;
            OnEnterPressed?.Invoke();
        }

        public bool IsEscapeKeyDown() => EscapeDown;
    }

    private sealed class FakeScreenService : IWin32ScreenService
    {
        public Func<ScreenFrame> FrameProvider { get; set; } = () => SyntheticFrameBuilder.CreateSyntheticLoginFrame(1280, 720);

        public ScreenFrame? CaptureRegion(Rect2D screenBounds) => FrameProvider();
    }

    private sealed class InstantSleepProvider : ISleepProvider
    {
        private readonly Action<int>? _onSleep;

        public InstantSleepProvider(Action<int>? onSleep = null)
        {
            _onSleep = onSleep;
        }

        public bool Sleep(int milliseconds, CancellationToken cancellationToken)
        {
            _onSleep?.Invoke(milliseconds);
            return !cancellationToken.IsCancellationRequested;
        }
    }

    private sealed class StubOcrService : ITextOcrService
    {
        public bool IsAvailable { get; set; }
        public string? Text { get; set; }
        public string? RecognizeText(ScreenFrame? frame, int timeoutMs = 250) => Text;
    }

    [Fact]
    public void RunLogin_AutoFocusWithTabAndFadeOut_CompletesLoginAndReturnsPaused()
    {
        var window = new FakeWindowService();
        var input = new FakeInputService();
        var screen = new FakeScreenService();
        var sleep = new InstantSleepProvider();
        var engine = new LoginAutomationEngine(window, input, screen, sleep);

        var states = new List<LoginEngineState>();
        engine.StateChanged += (state, _) => states.Add(state);

        input.OnLeftClick = _ => screen.FrameProvider = () => SyntheticFrameBuilder.CreateSyntheticLoginFrame(1280, 720, caretInId: true);
        input.OnTabPressed = () => screen.FrameProvider = () => SyntheticFrameBuilder.CreateSyntheticLoginFrame(1280, 720, caretInPw: true);
        input.OnEnterPressed = () => screen.FrameProvider = () => SyntheticFrameBuilder.CreateFilled(1280, 720, 8, 8, 8);

        var account = new AccountEntry { Id = "1", Username = "hero1", Password = "secretPassword" };
        var config = new AppConfig { AutoFocusGame = true, UseTabToSwitchFields = true, PostSubmitVerifyMs = 2000 };

        LoginRunResult result = engine.RunLogin(account, config, IntPtr.Zero, null, CancellationToken.None);

        Assert.Equal(LoginOutcome.Succeeded, result.Outcome);
        Assert.Equal(1, window.FocusCalls);
        Assert.True(input.TabCalls >= 1);
        Assert.Equal(2, input.ClearCalls);
        Assert.Contains("hero1", input.TypedTexts);
        Assert.Contains("secretPassword", input.TypedTexts);
        Assert.Equal(1, input.EnterCalls);
        Assert.Equal(LoginEngineState.Paused, states[^1]);
    }

    [Fact]
    public void RunLogin_AutoFocusDisabled_WaitsUntilGameFocusedThenSucceeds()
    {
        var window = new FakeWindowService { ForegroundHwnd = IntPtr.Zero };
        var input = new FakeInputService();
        var screen = new FakeScreenService();
        int sleepCount = 0;
        var sleep = new InstantSleepProvider(_ =>
        {
            sleepCount++;
            if (sleepCount == 2)
            {
                window.ForegroundHwnd = window.GameHwnd;
            }
        });
        input.OnLeftClick = _ => screen.FrameProvider = () => SyntheticFrameBuilder.CreateSyntheticLoginFrame(1280, 720, caretInId: true);
        input.OnTabPressed = () => screen.FrameProvider = () => SyntheticFrameBuilder.CreateSyntheticLoginFrame(1280, 720, caretInPw: true);
        input.OnEnterPressed = () => screen.FrameProvider = () => SyntheticFrameBuilder.CreateFilled(1280, 720, 10, 10, 10);

        var engine = new LoginAutomationEngine(window, input, screen, sleep);
        var account = new AccountEntry { Id = "1", Username = "waitUser", Password = "pw" };
        var config = new AppConfig { AutoFocusGame = false, UseTabToSwitchFields = true, PostSubmitVerifyMs = 2000 };

        LoginRunResult result = engine.RunLogin(account, config, IntPtr.Zero, null, CancellationToken.None);

        Assert.Equal(LoginOutcome.Succeeded, result.Outcome);
        Assert.Equal(0, window.FocusCalls);
        Assert.Equal(2, input.TypedTexts.Count);
        Assert.Contains("waitUser", input.TypedTexts);
        Assert.Contains("pw", input.TypedTexts);
    }

    [Fact]
    public void RunLogin_NoCaretInIdField_AbortsWithoutTypingAnything()
    {
        var window = new FakeWindowService { ForegroundHwnd = new IntPtr(12345) };
        var input = new FakeInputService();
        var screen = new FakeScreenService
        {
            FrameProvider = () => SyntheticFrameBuilder.CreateSyntheticLoginFrame(1280, 720, caretInId: false)
        };
        var engine = new LoginAutomationEngine(window, input, screen, new InstantSleepProvider());

        LoginRunResult result = engine.RunLogin(
            new AccountEntry { Id = "1", Username = "u", Password = "p" },
            new AppConfig { AutoFocusGame = true },
            IntPtr.Zero,
            null,
            CancellationToken.None);

        Assert.Equal(LoginOutcome.Error, result.Outcome);
        Assert.Single(input.Clicks);
        Assert.Empty(input.TypedTexts);
        Assert.Equal(0, input.EnterCalls);
    }

    [Fact]
    public void RunLogin_PreTypeOrangeError_StopsImmediatelyWithZeroInput()
    {
        var window = new FakeWindowService { ForegroundHwnd = new IntPtr(12345) };
        var input = new FakeInputService();
        var screen = new FakeScreenService
        {
            FrameProvider = () => SyntheticFrameBuilder.CreateSyntheticLoginFrame(1280, 720, includeOrangeError: true)
        };
        var engine = new LoginAutomationEngine(window, input, screen, new InstantSleepProvider());

        LoginRunResult result = engine.RunLogin(
            new AccountEntry { Id = "1", Username = "u", Password = "p" },
            new AppConfig { AutoFocusGame = true },
            IntPtr.Zero,
            null,
            CancellationToken.None);

        Assert.Equal(LoginOutcome.SafetyStopped, result.Outcome);
        Assert.Empty(input.Clicks);
        Assert.Empty(input.TypedTexts);
        Assert.Equal(0, input.EnterCalls);
        Assert.NotNull(result.ErrorDetail);
    }

    [Fact]
    public void RunLogin_PostSubmitOrangeError_StopsForSafetyAndReportsDetail()
    {
        var window = new FakeWindowService { ForegroundHwnd = new IntPtr(12345) };
        var input = new FakeInputService();
        var screen = new FakeScreenService
        {
            FrameProvider = () => SyntheticFrameBuilder.CreateSyntheticLoginFrame(1280, 720)
        };
        var ocr = new StubOcrService { IsAvailable = true, Text = "Password entry has failed 3 out of 1 times." };
        input.OnLeftClick = _ => screen.FrameProvider = () => SyntheticFrameBuilder.CreateSyntheticLoginFrame(1280, 720, caretInId: true);
        input.OnTabPressed = () => screen.FrameProvider = () => SyntheticFrameBuilder.CreateSyntheticLoginFrame(1280, 720, caretInPw: true);
        input.OnEnterPressed = () =>
            screen.FrameProvider = () => SyntheticFrameBuilder.CreateSyntheticLoginFrame(1280, 720, includeOrangeError: true);

        var engine = new LoginAutomationEngine(window, input, screen, new InstantSleepProvider(), ocr);
        LoginRunResult result = engine.RunLogin(
            new AccountEntry { Id = "1", Username = "u", Password = "wrong" },
            new AppConfig { AutoFocusGame = true, UseTabToSwitchFields = true, PostSubmitVerifyMs = 2000 },
            IntPtr.Zero,
            null,
            CancellationToken.None);

        Assert.Equal(LoginOutcome.SafetyStopped, result.Outcome);
        Assert.Equal(1, input.EnterCalls);
        Assert.NotNull(result.ErrorDetail);
        Assert.Contains("Password entry has failed", result.Message);
    }

    [Fact]
    public void RunLogin_LoginScreenNeverFadesOut_ReturnsTimedOutNotDone()
    {
        var window = new FakeWindowService { ForegroundHwnd = new IntPtr(12345) };
        var input = new FakeInputService();
        var screen = new FakeScreenService
        {
            FrameProvider = () => SyntheticFrameBuilder.CreateSyntheticLoginFrame(1280, 720)
        };
        input.OnLeftClick = _ => screen.FrameProvider = () => SyntheticFrameBuilder.CreateSyntheticLoginFrame(1280, 720, caretInId: true);
        input.OnTabPressed = () => screen.FrameProvider = () => SyntheticFrameBuilder.CreateSyntheticLoginFrame(1280, 720, caretInPw: true);

        var engine = new LoginAutomationEngine(window, input, screen, new InstantSleepProvider());
        LoginRunResult result = engine.RunLogin(
            new AccountEntry { Id = "1", Username = "u", Password = "p" },
            new AppConfig { AutoFocusGame = true, UseTabToSwitchFields = true, PostSubmitVerifyMs = 1000 },
            IntPtr.Zero,
            null,
            CancellationToken.None);

        Assert.Equal(LoginOutcome.TimedOut, result.Outcome);
    }

    [Fact]
    public void RunLogin_EscapePressedWhileWaiting_CancelsCleanly()
    {
        var window = new FakeWindowService { ForegroundHwnd = IntPtr.Zero, GameWindowExists = false };
        var input = new FakeInputService { EscapeDown = true };
        var screen = new FakeScreenService();
        var engine = new LoginAutomationEngine(window, input, screen, new InstantSleepProvider());

        LoginRunResult result = engine.RunLogin(
            new AccountEntry { Id = "1", Username = "u", Password = "p" },
            new AppConfig { AutoFocusGame = true },
            IntPtr.Zero,
            null,
            CancellationToken.None);

        Assert.Equal(LoginOutcome.Cancelled, result.Outcome);
        Assert.Empty(input.Clicks);
    }

    [Fact]
    public void RunLogin_LoginBoxHidden_PressesTabToRevealAndSucceeds()
    {
        var window = new FakeWindowService { ForegroundHwnd = new IntPtr(12345) };
        var input = new FakeInputService();
        var screen = new FakeScreenService
        {
            FrameProvider = () => SyntheticFrameBuilder.CreateFilled(1280, 720, 40, 40, 40)
        };

        input.OnTabPressed = () =>
        {
            if (input.TabCalls == 1)
            {
                screen.FrameProvider = () => SyntheticFrameBuilder.CreateSyntheticLoginFrame(1280, 720, caretInId: true);
            }
            else
            {
                screen.FrameProvider = () => SyntheticFrameBuilder.CreateSyntheticLoginFrame(1280, 720, caretInPw: true);
            }
        };
        input.OnEnterPressed = () => screen.FrameProvider = () => SyntheticFrameBuilder.CreateFilled(1280, 720, 8, 8, 8);

        var engine = new LoginAutomationEngine(window, input, screen, new InstantSleepProvider());
        LoginRunResult result = engine.RunLogin(
            new AccountEntry { Id = "1", Username = "hero1", Password = "pw" },
            new AppConfig { AutoFocusGame = true, UseTabToSwitchFields = true, FieldDetectTimeoutMs = 5000, PostSubmitVerifyMs = 2000 },
            IntPtr.Zero,
            null,
            CancellationToken.None);

        Assert.Equal(LoginOutcome.Succeeded, result.Outcome);
        Assert.True(input.TabCalls >= 1);
        Assert.Equal(0, input.EscapeCalls);
    }

    [Fact]
    public void RunLogin_LoginBoxHiddenAfterTab_PressesEscapeToRevealAndSucceeds()
    {
        var window = new FakeWindowService { ForegroundHwnd = new IntPtr(12345) };
        var input = new FakeInputService();
        var screen = new FakeScreenService
        {
            FrameProvider = () => SyntheticFrameBuilder.CreateFilled(1280, 720, 40, 40, 40)
        };

        input.OnEscapePressed = () =>
            screen.FrameProvider = () => SyntheticFrameBuilder.CreateSyntheticLoginFrame(1280, 720, caretInId: true);
        input.OnTabPressed = () =>
        {
            if (input.EscapeCalls >= 1)
            {
                screen.FrameProvider = () => SyntheticFrameBuilder.CreateSyntheticLoginFrame(1280, 720, caretInPw: true);
            }
        };
        input.OnEnterPressed = () => screen.FrameProvider = () => SyntheticFrameBuilder.CreateFilled(1280, 720, 8, 8, 8);

        var engine = new LoginAutomationEngine(window, input, screen, new InstantSleepProvider());
        LoginRunResult result = engine.RunLogin(
            new AccountEntry { Id = "1", Username = "hero1", Password = "pw" },
            new AppConfig { AutoFocusGame = true, UseTabToSwitchFields = true, FieldDetectTimeoutMs = 5000, PostSubmitVerifyMs = 2000 },
            IntPtr.Zero,
            null,
            CancellationToken.None);

        Assert.Equal(LoginOutcome.Succeeded, result.Outcome);
        Assert.True(input.TabCalls >= 1);
        Assert.Equal(1, input.EscapeCalls);
    }
}

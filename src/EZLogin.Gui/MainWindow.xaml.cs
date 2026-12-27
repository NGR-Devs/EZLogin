using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using EZLogin.Core.Configuration;
using EZLogin.Core.Interop;
using EZLogin.Core.Models;
using EZLogin.Core.Services;
using EZLogin.Core.Updates;
using EZLogin.Gui.Services;
using EZLogin.Gui.ViewModels;

namespace EZLogin.Gui;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<AccountRowViewModel> _accounts = [];
    private readonly AccountButtonStateMachine _stateMachine = new();
    private readonly Win32WindowService _windowService;
    private readonly Win32InputService _inputService;
    private readonly Win32ScreenService _screenService;
    private readonly WindowsOcrService _ocrService;
    private readonly LoginAutomationEngine _engine;
    private readonly WinEventMonitor _winEventMonitor = new();
    private readonly GitHubUpdateService _updateService = new();
    private readonly DispatcherTimer _topMostTimer;
    private readonly string _configPath;

    private AppConfig _config;
    private bool _isLoadingUi;
    private bool _isSafetyStopped;
    private bool _isCheckingUpdate;
    private string? _lastSafetyErrorSignature;
    private string? _acknowledgedErrorSignature;
    private IntPtr _hwnd;
    private IntPtr _lastGameHwnd;
    private CancellationTokenSource? _activeLoginCts;
    private string? _activeAccountId;

    public MainWindow()
    {
        InitializeComponent();
        ApplySilkroadCursor();

        _windowService = new Win32WindowService();
        _windowService.EnablePerMonitorDpiAwareness();
        _inputService = new Win32InputService(_windowService);
        _screenService = new Win32ScreenService();
        _ocrService = new WindowsOcrService();

        _configPath = ConfigManager.GetDefaultConfigFilePath();
        _config = ConfigManager.Load(_configPath, LoadEmbeddedConfigJson());

        _engine = new LoginAutomationEngine(
            _windowService,
            _inputService,
            _screenService,
            new SystemSleepProvider(),
            _ocrService);

        _engine.StateChanged += Engine_StateChanged;
        _engine.RequestEnsureTopMost += () => Dispatcher.BeginInvoke(EnsureTopMostSafe);

        AccountsList.ItemsSource = _accounts;

        LoadAccountsFromVault();
        LoadConfigToUi();
        RestoreWindowPosition();

        _winEventMonitor.ForegroundChanged += (_, fgHwnd) =>
        {
            if (_windowService.IsWindowLikelyGame(
                fgHwnd,
                _config.GameWindowTitleKeywords,
                _config.GameProcessNames,
                allowAnyNonShellFallback: false))
            {
                _lastGameHwnd = fgHwnd;
            }

            Dispatcher.BeginInvoke(EnsureTopMostSafe);
        };
        _ = _winEventMonitor.Start();

        _topMostTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(400)
        };
        _topMostTimer.Tick += (_, _) => EnsureTopMostSafe();
        _topMostTimer.Start();

        UpdateEmptyHint();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        EnsureTopMostSafe();
    }

    private void ApplySilkroadCursor()
    {
        try
        {
            var streamInfo = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/Theme/silkroad_cursor.cur", UriKind.Absolute));
            if (streamInfo?.Stream is not null)
            {
                using Stream s = streamInfo.Stream;
                Cursor = new Cursor(s);
            }
        }
        catch
        {
            // Keep default cursor if custom .cur cannot be loaded.
        }
    }

    private void LoadConfigToUi()
    {
        _isLoadingUi = true;
        try
        {
            ChkAutoFocusGame.IsChecked = _config.AutoFocusGame;
            ChkUseTabSwitch.IsChecked = _config.UseTabToSwitchFields;
            ChkUseConnectBtn.IsChecked = _config.UseConnectButtonToSubmit;
        }
        finally
        {
            _isLoadingUi = false;
        }
    }

    private void LoadAccountsFromVault()
    {
        foreach (AccountRowViewModel existing in _accounts)
        {
            existing.PropertyChanged -= AccountRow_PropertyChanged;
        }

        _accounts.Clear();
        List<AccountEntry> stored = AccountVaultStore.LoadAccounts();
        foreach (AccountEntry entry in stored)
        {
            var vm = new AccountRowViewModel(entry);
            vm.PropertyChanged += AccountRow_PropertyChanged;
            _accounts.Add(vm);
        }

        UpdateDeleteButtonState();
    }

    private void AccountRow_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AccountRowViewModel.IsSelected))
        {
            UpdateDeleteButtonState();
        }
    }

    private void UpdateDeleteButtonState()
    {
        BtnDeleteSelected.IsEnabled = _accounts.Any(static a => a.IsSelected);
    }

    private void SaveAccountsToVault()
    {
        var entries = _accounts.Select(static vm => vm.ToEntry()).ToList();
        _ = AccountVaultStore.SaveAccounts(entries);
    }

    private void RestoreWindowPosition()
    {
        Rect workArea = SystemParameters.WorkArea;
        if (_config.WindowLeft.HasValue && _config.WindowTop.HasValue)
        {
            double left = _config.WindowLeft.Value;
            double top = _config.WindowTop.Value;
            double maxLeft = workArea.Right - Math.Max(120, Width);
            double maxTop = workArea.Bottom - Math.Max(120, Height);

            if (left >= workArea.Left - 10 && left <= maxLeft + 10
                && top >= workArea.Top - 10 && top <= maxTop + 10)
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = Math.Clamp(left, workArea.Left, Math.Max(workArea.Left, maxLeft));
                Top = Math.Clamp(top, workArea.Top, Math.Max(workArea.Top, maxTop));
                return;
            }
        }

        // Default to the right edge of the work area so EZLogin never overlaps the center login panel.
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = Math.Max(workArea.Left, workArea.Right - Width - 24);
        Top = Math.Max(workArea.Top, workArea.Top + ((workArea.Height - Height) / 2.0));
    }

    private void EnsureTopMostSafe()
    {
        if (!IsVisible || WindowState == WindowState.Minimized || _hwnd == IntPtr.Zero)
        {
            return;
        }

        _windowService.EnsureTopMostNoActivate(_hwnd);
    }

    private void EnsureNotObstructingFields(Rect2D fieldsUnionScreenPx)
    {
        Dispatcher.Invoke(() =>
        {
            PresentationSource? source = PresentationSource.FromVisual(this);
            double dpiX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
            double dpiY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

            var windowScreenRect = new Rect2D(
                (int)Math.Round(Left * dpiX),
                (int)Math.Round(Top * dpiY),
                (int)Math.Round((Left + ActualWidth) * dpiX),
                (int)Math.Round((Top + ActualHeight) * dpiY));

            var paddedFields = new Rect2D(
                fieldsUnionScreenPx.Left - 16,
                fieldsUnionScreenPx.Top - 16,
                fieldsUnionScreenPx.Right + 16,
                fieldsUnionScreenPx.Bottom + 16);

            if (!windowScreenRect.Intersects(paddedFields))
            {
                return;
            }

            Rect workArea = SystemParameters.WorkArea;
            double targetLeftDip = (paddedFields.Right / dpiX) + 18;
            if (targetLeftDip + ActualWidth > workArea.Right)
            {
                targetLeftDip = (paddedFields.Left / dpiX) - ActualWidth - 18;
            }

            Left = Math.Clamp(targetLeftDip, workArea.Left, Math.Max(workArea.Left, workArea.Right - ActualWidth));
        });
    }

    private void SyncAllButtonStatesFromMachine()
    {
        foreach (AccountRowViewModel row in _accounts)
        {
            row.State = _stateMachine.GetState(row.Id);
        }
    }

    private async void BtnAccountAction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string accountId })
        {
            return;
        }

        AccountRowViewModel? accountRow = _accounts.FirstOrDefault(a => a.Id == accountId);
        if (accountRow is null)
        {
            return;
        }

        AccountClickTransition transition = _stateMachine.OnAccountButtonClicked(accountId);
        SyncAllButtonStatesFromMachine();

        if (transition.Action == AccountClickAction.ResetDoneToLogin)
        {
            SetFooterStatus($"Reset {accountRow.Username} to Login.", isWarning: false);
            return;
        }

        if (transition.Action == AccountClickAction.CancelInProgress)
        {
            CancelActiveLogin();
            SetStatusBadge("Paused", StatusTone.Paused);
            SetFooterStatus("Cancelled.", isWarning: false);
            return;
        }

        // Starting a new login cancels any prior run and clears an active safety-stop lock,
        // acknowledging the last error signature only if the user explicitly retries.
        CancelActiveLogin();
        if (_isSafetyStopped)
        {
            _acknowledgedErrorSignature = _lastSafetyErrorSignature;
            _isSafetyStopped = false;
        }

        _activeAccountId = accountId;
        var cts = new CancellationTokenSource();
        _activeLoginCts = cts;

        AccountEntry entry = accountRow.ToEntry();
        AppConfig snapshotConfig = _config;
        IntPtr preferredGame = _lastGameHwnd;
        string? ackSig = _acknowledgedErrorSignature;

        SetFooterStatus($"Preparing login for {entry.Username}...", isWarning: false);

        LoginRunResult result = await Task.Run(() =>
            _engine.RunLogin(entry, snapshotConfig, preferredGame, ackSig, cts.Token, EnsureNotObstructingFields));

        if (!ReferenceEquals(_activeLoginCts, cts))
        {
            // A newer click superseded this run.
            cts.Dispose();
            return;
        }

        _activeLoginCts = null;
        _activeAccountId = null;
        cts.Dispose();

        switch (result.Outcome)
        {
            case LoginOutcome.Succeeded:
                _stateMachine.MarkLoginSucceeded(accountId);
                _acknowledgedErrorSignature = null;
                _lastSafetyErrorSignature = null;
                _isSafetyStopped = false;
                SyncAllButtonStatesFromMachine();
                SetStatusBadge("Paused", StatusTone.Paused);
                SetFooterStatus($"Done | Logged in {entry.Username}. Click Done to reset.", isWarning: false);
                break;

            case LoginOutcome.SafetyStopped:
                _stateMachine.MarkLoginAbortedOrFailed(accountId);
                _isSafetyStopped = true;
                _lastSafetyErrorSignature = result.ErrorDetail?.SignatureHash;
                SyncAllButtonStatesFromMachine();
                SetStatusBadge("Stopped", StatusTone.Stopped);
                SetFooterStatus($"SAFETY STOP | {result.Message}", isWarning: true);
                break;

            case LoginOutcome.Cancelled:
                _stateMachine.MarkLoginAbortedOrFailed(accountId);
                SyncAllButtonStatesFromMachine();
                SetStatusBadge("Paused", StatusTone.Paused);
                SetFooterStatus(result.Message, isWarning: false);
                break;

            default:
                _stateMachine.MarkLoginAbortedOrFailed(accountId);
                SyncAllButtonStatesFromMachine();
                SetStatusBadge("Paused", StatusTone.Paused);
                SetFooterStatus(result.Message, isWarning: true);
                break;
        }

        EnsureTopMostSafe();
    }

    private void CancelActiveLogin()
    {
        CancellationTokenSource? cts = _activeLoginCts;
        string? previousActiveId = _activeAccountId;
        _activeLoginCts = null;
        _activeAccountId = null;

        if (cts is not null)
        {
            try
            {
                cts.Cancel();
            }
            catch
            {
                // Ignore if already disposed.
            }
        }

        if (previousActiveId is not null && _stateMachine.GetState(previousActiveId) == AccountButtonState.InProgress)
        {
            _stateMachine.MarkLoginAbortedOrFailed(previousActiveId);
            SyncAllButtonStatesFromMachine();
        }
    }

    private void Engine_StateChanged(LoginEngineState state, string message)
    {
        Dispatcher.BeginInvoke(() =>
        {
            switch (state)
            {
                case LoginEngineState.Paused:
                    if (!_isSafetyStopped)
                    {
                        SetStatusBadge("Paused", StatusTone.Paused);
                    }
                    break;

                case LoginEngineState.WaitingForGame:
                    SetStatusBadge("Waiting", StatusTone.Active);
                    SetFooterStatus(message, isWarning: false);
                    break;

                case LoginEngineState.FocusingGame:
                    SetStatusBadge("Focusing", StatusTone.Active);
                    SetFooterStatus(message, isWarning: false);
                    break;

                case LoginEngineState.DetectingFields:
                    SetStatusBadge("Detecting", StatusTone.Active);
                    SetFooterStatus(message, isWarning: false);
                    break;

                case LoginEngineState.TypingCredentials:
                    SetStatusBadge("Logging In", StatusTone.Active);
                    SetFooterStatus(message, isWarning: false);
                    break;

                case LoginEngineState.Verifying:
                    SetStatusBadge("Verifying", StatusTone.Active);
                    SetFooterStatus(message, isWarning: false);
                    break;

                case LoginEngineState.StoppedForSafety:
                    SetStatusBadge("Stopped", StatusTone.Stopped);
                    SetFooterStatus($"SAFETY STOP | {message}", isWarning: true);
                    break;
            }
        });
    }

    private enum StatusTone
    {
        Paused,
        Active,
        Stopped
    }

    private void SetStatusBadge(string text, StatusTone tone)
    {
        RunStatusText.Text = text;
        switch (tone)
        {
            case StatusTone.Active:
                RunStatusText.Foreground = new SolidColorBrush(Color.FromRgb(0x6E, 0xE8, 0x89));
                StatusBadge.BorderBrush = new SolidColorBrush(Color.FromRgb(0x49, 0xC8, 0x62));
                break;

            case StatusTone.Stopped:
                RunStatusText.Foreground = (Brush)FindResource("SafetyOrangeText");
                StatusBadge.BorderBrush = (Brush)FindResource("SafetyOrangeText");
                break;

            default:
                RunStatusText.Foreground = (Brush)FindResource("AmberNoticeText");
                StatusBadge.BorderBrush = new SolidColorBrush(Color.FromRgb(0xB7, 0x8D, 0x44));
                break;
        }
    }

    private void SetFooterStatus(string text, bool isWarning)
    {
        TxtFooterStatus.Text = text;
        TxtFooterStatus.Foreground = isWarning
            ? (Brush)FindResource("SafetyOrangeText")
            : new SolidColorBrush(Color.FromRgb(0xCF, 0xC3, 0xA6));
    }

    private void StatusBadge_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_activeLoginCts is not null)
        {
            CancelActiveLogin();
            SetStatusBadge("Paused", StatusTone.Paused);
            SetFooterStatus("Cancelled.", isWarning: false);
            return;
        }

        if (_isSafetyStopped)
        {
            _acknowledgedErrorSignature = _lastSafetyErrorSignature;
            _isSafetyStopped = false;
            SetStatusBadge("Paused", StatusTone.Paused);
            SetFooterStatus("Safety lock cleared. Ready to retry.", isWarning: false);
        }
    }

    private void BtnAddAccount_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new AccountDialog { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            var entry = new AccountEntry
            {
                Id = Guid.NewGuid().ToString("N"),
                Username = dialog.AccountUsername,
                Nickname = dialog.AccountNickname,
                Password = dialog.AccountPassword
            };

            var vm = new AccountRowViewModel(entry);
            vm.PropertyChanged += AccountRow_PropertyChanged;
            _accounts.Add(vm);
            SaveAccountsToVault();
            UpdateEmptyHint();
            UpdateDeleteButtonState();
            SetFooterStatus($"Added account {entry.Username}.", isWarning: false);
        }
    }

    private void BtnDeleteSelected_Click(object sender, RoutedEventArgs e)
    {
        List<AccountRowViewModel> selected = _accounts.Where(static a => a.IsSelected).ToList();
        if (selected.Count == 0)
        {
            UpdateDeleteButtonState();
            SetFooterStatus("Check one or more accounts to delete.", isWarning: false);
            return;
        }

        var confirm = new ConfirmDeleteDialog(selected.Count) { Owner = this };
        if (confirm.ShowDialog() != true)
        {
            return;
        }

        List<string> removedIds = selected.Select(static a => a.Id).ToList();
        if (_activeAccountId is not null && removedIds.Contains(_activeAccountId))
        {
            CancelActiveLogin();
        }

        foreach (AccountRowViewModel row in selected)
        {
            row.PropertyChanged -= AccountRow_PropertyChanged;
            _ = _accounts.Remove(row);
        }

        _stateMachine.RemoveAccounts(removedIds);
        SaveAccountsToVault();
        UpdateEmptyHint();
        UpdateDeleteButtonState();
        SetFooterStatus($"Deleted {selected.Count} account(s).", isWarning: false);
    }

    private void AccountRow_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount != 2)
        {
            return;
        }

        if (e.OriginalSource is DependencyObject dep)
        {
            DependencyObject? current = dep;
            while (current is not null)
            {
                if (current is Button or CheckBox)
                {
                    return;
                }

                current = VisualTreeHelper.GetParent(current);
            }
        }

        if (sender is FrameworkElement { DataContext: AccountRowViewModel row })
        {
            var dialog = new AccountDialog(row.Username, row.Password, row.Nickname) { Owner = this };
            if (dialog.ShowDialog() == true)
            {
                row.Username = dialog.AccountUsername;
                row.Nickname = dialog.AccountNickname;
                row.Password = dialog.AccountPassword;
                SaveAccountsToVault();
                SetFooterStatus($"Updated account {row.Username}.", isWarning: false);
            }
        }
    }

    private void OptionCheckbox_Changed(object sender, RoutedEventArgs e)
    {
        if (_isLoadingUi)
        {
            return;
        }

        _config.AutoFocusGame = ChkAutoFocusGame.IsChecked == true;
        _config.UseTabToSwitchFields = ChkUseTabSwitch.IsChecked == true;
        _config.UseConnectButtonToSubmit = ChkUseConnectBtn.IsChecked == true;
        TrySaveConfig();
    }

    private void UpdateEmptyHint()
    {
        TxtEmptyHint.Visibility = _accounts.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _activeLoginCts is not null)
        {
            CancelActiveLogin();
            SetStatusBadge("Paused", StatusTone.Paused);
            SetFooterStatus("Cancelled via ESC.", isWarning: false);
            e.Handled = true;
        }
    }

    private void Window_Deactivated(object sender, EventArgs e)
    {
        EnsureTopMostSafe();
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            DragMove();
            EnsureTopMostSafe();
        }
    }

    private void BtnMinimizeWindow_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void BtnCloseWindow_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
    {
        CancelActiveLogin();
        _topMostTimer.Stop();
        _winEventMonitor.Dispose();
        _screenService.Dispose();

        if (WindowState == WindowState.Normal)
        {
            _config.WindowLeft = Left;
            _config.WindowTop = Top;
        }

        TrySaveConfig();
    }

    private void BtnRunGame_Click(object sender, RoutedEventArgs e)
    {
        string path = _config.GameLauncherPath?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Select Game Launcher Executable",
                Filter = "Executable files (*.exe)|*.exe|All files (*.*)|*.*",
                CheckFileExists = true
            };

            if (dialog.ShowDialog(this) != true)
            {
                return;
            }

            _config.GameLauncherPath = dialog.FileName;
            TrySaveConfig();
            SetFooterStatus($"Game launcher set: {Path.GetFileName(dialog.FileName)}. Click Run Game to launch.", isWarning: false);
            return;
        }

        try
        {
            _ = Process.Start(new ProcessStartInfo(path)
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(path) ?? string.Empty
            });
            SetFooterStatus($"Launching {Path.GetFileName(path)}...", isWarning: false);
        }
        catch (Exception ex)
        {
            SetFooterStatus($"Could not launch game: {ex.Message}", isWarning: true);
        }
    }

    private void BtnRunGame_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_config.GameLauncherPath))
        {
            SetFooterStatus("No game launcher path configured yet.", isWarning: false);
            e.Handled = true;
            return;
        }

        MessageBoxResult answer = MessageBox.Show(
            this,
            $"Reset the configured game launcher path?\n\n{_config.GameLauncherPath}",
            "EZLogin - Reset Launcher",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (answer == MessageBoxResult.Yes)
        {
            _config.GameLauncherPath = string.Empty;
            TrySaveConfig();
            SetFooterStatus("Game launcher path reset. Click Run Game to select a new .exe.", isWarning: false);
        }

        EnsureTopMostSafe();
        e.Handled = true;
    }

    private async void BtnCheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        if (_isCheckingUpdate)
        {
            return;
        }

        _isCheckingUpdate = true;
        BtnCheckUpdates.IsEnabled = false;
        SetFooterStatus("Checking GitHub for updates...", isWarning: false);

        try
        {
            UpdateCheckResult result = await _updateService.CheckForUpdatesAsync();
            if (!string.IsNullOrEmpty(result.ErrorMessage))
            {
                SetFooterStatus($"Update check failed: {result.ErrorMessage}", isWarning: true);
                return;
            }

            if (result.UpdateAvailable)
            {
                ImgUpdateIcon.Source = new BitmapImage(new Uri("pack://application:,,,/Assets/Theme/update.png", UriKind.Absolute));
                var progress = new Progress<string>(msg => Dispatcher.BeginInvoke(() => SetFooterStatus(msg, isWarning: false)));
                (bool started, string? applyError) = await _updateService.DownloadAndApplyUpdateAsync(result, progress);
                if (started)
                {
                    SetFooterStatus($"Updating to {result.TagName}...", isWarning: false);
                    Application.Current.Shutdown();
                    return;
                }

                SetFooterStatus($"Auto-update failed: {applyError}", isWarning: true);
            }
            else
            {
                ImgUpdateIcon.Source = new BitmapImage(new Uri("pack://application:,,,/Assets/Theme/updated.png", UriKind.Absolute));
                SetFooterStatus($"Up to date (v{result.CurrentVersion.Major}.{result.CurrentVersion.Minor}.{result.CurrentVersion.Build}).", isWarning: false);
            }
        }
        finally
        {
            BtnCheckUpdates.IsEnabled = true;
            _isCheckingUpdate = false;
        }
    }

    private void BtnAbout_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new AboutDialog { Owner = this };
        _ = dialog.ShowDialog();
        EnsureTopMostSafe();
    }

    private static string? LoadEmbeddedConfigJson()
    {
        try
        {
            Assembly assembly = Assembly.GetExecutingAssembly();
            string? resourceName = assembly
                .GetManifestResourceNames()
                .FirstOrDefault(static n => n.EndsWith("config.json", StringComparison.OrdinalIgnoreCase));

            if (resourceName is null)
            {
                return null;
            }

            using Stream? stream = assembly.GetManifestResourceStream(resourceName);
            if (stream is null)
            {
                return null;
            }

            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        catch
        {
            return null;
        }
    }

    private void TrySaveConfig()
    {
        try
        {
            ConfigManager.Save(_configPath, _config);
        }
        catch
        {
            // Ignore non-fatal config persistence errors on shutdown.
        }
    }
}

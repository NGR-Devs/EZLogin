using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace EZLogin.Gui;

public partial class App : Application
{
    private const string SingleInstanceMutexName = @"Local\NGR_Devs_EZLogin_SingleInstance_v1";
    private const int SwRestore = 9;

    private Mutex? _singleInstanceMutex;
    private bool _ownsSingleInstanceMutex;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    protected override void OnStartup(StartupEventArgs e)
    {
        _singleInstanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool createdNew);
        if (!createdNew)
        {
            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;

            if (!TryBringExistingInstanceToFront())
            {
                MessageBox.Show(
                    "EZLogin is already running.",
                    "EZLogin",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }

            Shutdown(0);
            return;
        }

        _ownsSingleInstanceMutex = true;

        DispatcherUnhandledException += App_DispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += CurrentDomain_UnhandledException;
        TaskScheduler.UnobservedTaskException += TaskScheduler_UnobservedTaskException;

        base.OnStartup(e);

        try
        {
            var mainWindow = new MainWindow();
            MainWindow = mainWindow;
            mainWindow.Show();
        }
        catch (Exception ex)
        {
            ReportFatalError("Error starting EZLogin", ex);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_singleInstanceMutex is not null)
        {
            if (_ownsSingleInstanceMutex)
            {
                try
                {
                    _singleInstanceMutex.ReleaseMutex();
                }
                catch (ApplicationException)
                {
                    // Ignore if mutex was already abandoned or released.
                }
            }

            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
        }

        base.OnExit(e);
    }

    private static bool TryBringExistingInstanceToFront()
    {
        try
        {
            using Process current = Process.GetCurrentProcess();
            foreach (Process process in Process.GetProcessesByName(current.ProcessName))
            {
                using (process)
                {
                    if (process.Id == current.Id)
                    {
                        continue;
                    }

                    IntPtr handle = process.MainWindowHandle;
                    if (handle == IntPtr.Zero)
                    {
                        continue;
                    }

                    if (IsIconic(handle))
                    {
                        _ = ShowWindow(handle, SwRestore);
                    }

                    _ = SetForegroundWindow(handle);
                    return true;
                }
            }
        }
        catch
        {
            // Ignore process inspection failures.
        }

        return false;
    }

    private void App_DispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        ReportFatalError("Unexpected UI error", e.Exception);
        e.Handled = true;
    }

    private static void CurrentDomain_UnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
        {
            ReportFatalError("Critical runtime error", ex);
        }
    }

    private static void TaskScheduler_UnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        WriteErrorLog("Background task error", e.Exception);
        e.SetObserved();
    }

    private static void ReportFatalError(string title, Exception ex)
    {
        WriteErrorLog(title, ex);
        try
        {
            MessageBox.Show(
                $"{title}:\n\n{ex.Message}\n\nDetails saved to ezlogin_error.log",
                "EZLogin - Error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        catch
        {
            // Ignore UI errors if dispatcher is unavailable.
        }
    }

    private static void WriteErrorLog(string context, Exception ex)
    {
        try
        {
            string logPath = Path.Combine(AppContext.BaseDirectory, "ezlogin_error.log");
            string content = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {context}: {ex}\r\n\r\n";
            File.AppendAllText(logPath, content);
        }
        catch
        {
            // Ignore logging failures.
        }
    }
}

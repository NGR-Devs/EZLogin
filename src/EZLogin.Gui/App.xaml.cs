using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace EZLogin.Gui;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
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

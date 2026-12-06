using System.Windows;
using System.Windows.Threading;

namespace SantaRobotStudio.App;

/// <summary>
/// Application entry. Installs the last-resort error handlers: an unexpected error is logged,
/// motion is stopped and disabled, and the operator gets a clear message. The app never
/// disappears silently.
/// </summary>
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            ErrorLog.Write("Unobserved background task error", args.Exception);
            args.SetObserved();
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            ErrorLog.Write("Fatal error (application terminating)", args.ExceptionObject as Exception);

        ErrorLog.Prune();
        ErrorLog.Write("Application started");
        base.OnStartup(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        ErrorLog.Write("Application exited");
        base.OnExit(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        ErrorLog.Write("Unexpected UI error", e.Exception);
        e.Handled = true; // keep the operator UI (and the STOP button) available

        if (MainWindow is MainWindow main) main.OnUnexpectedError();

        var text =
            "An unexpected error occurred. Robot motion was stopped and motion is disabled.\n\n" +
            e.Exception.Message + "\n\n" +
            "Details were written to:\n" + ErrorLog.Folder + "\n\n" +
            "Check the robot, then enable motion again. If the error repeats, restart the application.";
        const string title = "Santa Robot Studio: unexpected error";
        try
        {
            AppDialog.Show(MainWindow, title, text, DialogKind.Error);
        }
        catch (Exception dialogError)
        {
            // The UI itself may be the problem: fall back to the native dialog, which always works.
            ErrorLog.Write("Error dialog failed", dialogError);
            MessageBox.Show(text, title, MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}

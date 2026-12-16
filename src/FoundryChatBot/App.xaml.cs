using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace FoundryChatBot;

public partial class App : Application
{
    private Mutex? _appMutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        try
        {
            // Hold a named mutex without blocking multiple windows so the installer/uninstaller can detect running instances.
            _appMutex = new Mutex(false, "FoundryChatBot_App_Mutex");
        }
        catch (UnauthorizedAccessException)
        {
            // Another instance running with higher privileges in this session already holds the mutex.
        }

        base.OnStartup(e);

        AppDomain.CurrentDomain.UnhandledException += (sender, args) =>
        {
            LogCrash("AppDomain", args.ExceptionObject as Exception);
        };

        DispatcherUnhandledException += (sender, args) =>
        {
            LogCrash("Dispatcher", args.Exception);
            args.Handled = true;
            MessageBox.Show(
                $"An unexpected error occurred:\n\n{args.Exception?.Message}\n\nPlease see crash log for details.",
                "Foundry ChatBot Error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        };
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _appMutex?.Dispose();
        _appMutex = null;
        base.OnExit(e);
    }

    private static void LogCrash(string source, Exception? ex)
    {
        try
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FoundryChatBot");
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, "crash.log");
            File.AppendAllText(file, $"[{DateTime.UtcNow:u}] [{source}] {ex?.ToString()}\n\n");
        }
        catch
        {
            // Ignore failure writing crash log
        }
    }
}

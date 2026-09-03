using System;
using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace FoundryChatBot;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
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

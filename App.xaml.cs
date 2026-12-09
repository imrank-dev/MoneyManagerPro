using System;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using MoneyManagerPro.Data;
using MoneyManagerPro.Views;

namespace MoneyManagerPro;

public partial class App : Application
{
    private static string LogPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MoneyManagerPro", "startup-error.log");

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        DispatcherUnhandledException += (_, args) =>
        {
            WriteError(args.Exception);
            MessageBox.Show(
                $"An unexpected error occurred. Details were saved to:\n{LogPath}\n\n{args.Exception.Message}",
                "Money Manager Pro error", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };

        try
        {
            ShowLoginAndDashboard(new Database());
        }
        catch (Exception ex)
        {
            WriteError(ex);
            MessageBox.Show(
                $"Money Manager Pro could not open the dashboard.\n\n{ex.Message}\n\nDiagnostic log: {LogPath}",
                "Startup error", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
        }
    }

    private void ShowLoginAndDashboard(Database database)
    {
        var login = new LoginWindow(database);
        if (login.ShowDialog() != true || login.AuthenticatedUser is null)
        {
            Shutdown();
            return;
        }

        database.SwitchUser(login.AuthenticatedUser);
        var dashboard = new MainWindow(database, login.AuthenticatedUser);
        MainWindow = dashboard;
        dashboard.Closed += (_, _) =>
        {
            if (dashboard.SignOutRequested)
            {
                try
                {
                    ShowLoginAndDashboard(database);
                }
                catch (Exception ex)
                {
                    WriteError(ex);
                    MessageBox.Show(
                        $"Could not switch users.\n\n{ex.Message}\n\nDiagnostic log: {LogPath}",
                        "User switch error", MessageBoxButton.OK, MessageBoxImage.Error);
                    Shutdown();
                }
            }
            else
            {
                Shutdown();
            }
        };
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        dashboard.Show();
    }

    private static void WriteError(Exception ex)
    {
        try
        {
            var folder = Path.GetDirectoryName(LogPath)!;
            Directory.CreateDirectory(folder);
            File.AppendAllText(LogPath,
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\r\n\r\n");
        }
        catch { /* Logging must never prevent the application from reporting an error. */ }
    }
}

using System.IO;
using System.Windows;
using System.Windows.Threading;
using AgriMunim.Core.Security;
using AgriMunim.Data;
using AgriMunim.Desktop.Services;
using AgriMunim.Desktop.Views;

namespace AgriMunim.Desktop;

public partial class App : Application
{
    public static AppSession Session { get; private set; } = null!;

    private Mutex? _instanceMutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        _instanceMutex = new Mutex(initiallyOwned: true, @"Local\AgriMunim.SingleInstance", out var isFirstInstance);
        if (!isFirstInstance)
        {
            MessageBox.Show(
                "AgriMunim is already open in another window. Close that window first.",
                "AgriMunim",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            Shutdown(0);
            return;
        }

        if (SelfInstaller.TryInstallAndRelaunch())
        {
            Shutdown(0);
            return;
        }

        if (!Licensed())
        {
            var activation = new ActivationWindow();
            if (activation.ShowDialog() != true)
            {
                Shutdown(0);
                return;
            }
        }

        try
        {
            var dataFolder = AppPaths.DataFolder;
            Directory.CreateDirectory(dataFolder);
            DataFolderSecurity.RestrictToCurrentUser(dataFolder);

            var database = new AppDatabase(AppPaths.DatabaseFile);
            database.Migrate();

            Session = new AppSession(database, new AppLogger(AppPaths.LogsFolder));
            Session.Logger.Info("App", $"Started, schema version applied");
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"AgriMunim could not open its local database.\n\n{ex.Message}\n\nNothing was changed.",
                "AgriMunim",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        DispatcherUnhandledException += OnUnhandled;

        if (!Session.Business.HasProfile())
        {
            var setup = new SetupWindow(Session);
            if (setup.ShowDialog() != true)
            {
                Shutdown(0);
                return;
            }
        }

        Session.Reload();

        if (Session.PinRequired && !TryUnlock())
        {
            Shutdown(0);
            return;
        }

        var main = new MainWindow(Session);
        MainWindow = main;
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        main.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _instanceMutex?.Dispose();
        base.OnExit(e);
    }

    private static bool Licensed()
    {
        var machineId = License.MachineId(MachineIdentity.Seed());
        return LicenseFile.IsLicensedFor(machineId);
    }

    private static bool TryUnlock()
    {
        var lockWindow = new LockWindow(Session);
        return lockWindow.ShowDialog() == true;
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs args)
    {
        Session?.Logger.Error("Unhandled", args.Exception.ToString());
        MessageBox.Show(
            $"Something went wrong and the last action was not completed.\n\nThe problem was written to the error log:\n{Session?.Logger.Folder}",
            "AgriMunim",
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
        args.Handled = true;
    }
}

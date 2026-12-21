using CopyApp.Platform;
using CopyApp.Services;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace CopyApp;

public partial class App : Application
{
    public static AppCoordinator Coordinator { get; private set; } = null!;
    public static MainWindow? MainWindowInstance { get; private set; }

    private TrayIconService? _trayIconService;
    private bool _isExiting;

    public App()
    {
        InitializeComponent();
    }

    protected override async void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        // Single-instance guard: if CopyApp is already running in the tray, focus its window instead of spawning a second process.
        try
        {
            var mainInstance = AppInstance.FindOrRegisterForKey("CopyApp_MainInstance");
            if (!mainInstance.IsCurrent)
            {
                var activatedArgs = AppInstance.GetCurrent().GetActivatedEventArgs();
                await mainInstance.RedirectActivationToAsync(activatedArgs);
                Environment.Exit(0);
                return;
            }

            mainInstance.Activated += OnSecondInstanceActivated;
        }
        catch
        {
            // Ignore in unpackaged scenarios where AppInstance redirection is unavailable.
        }

        Coordinator = new AppCoordinator();
        await Coordinator.InitializeAsync();

        MainWindowInstance = new MainWindow(Coordinator);
        Coordinator.Theme.AttachWindow(MainWindowInstance);

        _trayIconService = new TrayIconService(
            Coordinator.Localization,
            onOpenRequested: ShowMainWindow,
            onExitRequested: ExitApplication,
            onToggleAutoCopyRequested: () => Coordinator.ToggleAutoCopyAsync(),
            onHistoryItemClicked: item => Coordinator.CopyHistoryItemToClipboardAsync(item));

        _trayIconService.Initialize();
        await RefreshTrayMenuAsync();

        Coordinator.HistoryChanged += (_, _) => DispatchRefreshTray();
        Coordinator.SettingsChanged += (_, _) => DispatchRefreshTray();
        Coordinator.Localization.LanguageChanged += (_, _) => DispatchRefreshTray();

        if (ShouldStartMinimizedToTray(args))
        {
            // Stay completely hidden in the system tray without ever showing or flashing the window.
            MainWindowInstance.HideToTray();
        }
        else
        {
            MainWindowInstance.Activate();
        }
    }

    private void OnSecondInstanceActivated(object? sender, AppActivationArguments e)
    {
        // Only show the window when the user manually re-launches the app (not on StartupTask).
        if (e.Kind != ExtendedActivationKind.StartupTask)
        {
            ShowMainWindow();
        }
    }

    private static bool ShouldStartMinimizedToTray(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        if (Environment.GetCommandLineArgs().Any(a =>
                a.Equals("--minimized", StringComparison.OrdinalIgnoreCase) ||
                a.Equals("-minimized", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        if (args.Arguments?.Contains("minimized", StringComparison.OrdinalIgnoreCase) == true)
        {
            return true;
        }

        try
        {
            var activatedArgs = AppInstance.GetCurrent().GetActivatedEventArgs();
            if (activatedArgs.Kind == ExtendedActivationKind.StartupTask)
            {
                return true;
            }
        }
        catch
        {
        }

        // Honor the user's "Start minimized to tray" setting on every launch.
        return Coordinator.Settings.StartMinimizedToTray;
    }

    private void DispatchRefreshTray()
    {
        MainWindowInstance?.DispatcherQueue.TryEnqueue(async () => await RefreshTrayMenuAsync());
    }

    private async Task RefreshTrayMenuAsync()
    {
        if (_trayIconService is null || _isExiting)
        {
            return;
        }

        var recent = await Coordinator.HistoryRepository.GetRecentAsync(
            Coordinator.Settings.TrayHistoryCount,
            pinnedFirst: false);

        _trayIconService.UpdateMenu(
            recent,
            Coordinator.Settings.IsAutoCopyEnabled,
            Coordinator.Settings.TrayPreviewLength);
    }

    public void ShowMainWindow()
    {
        MainWindowInstance?.DispatcherQueue.TryEnqueue(() =>
        {
            MainWindowInstance?.ShowFromTray();
        });
    }

    public void ExitApplication()
    {
        if (_isExiting)
        {
            return;
        }

        _isExiting = true;
        var dispatcher = MainWindowInstance?.DispatcherQueue;
        if (dispatcher is not null)
        {
            dispatcher.TryEnqueue(() =>
            {
                try { _trayIconService?.Dispose(); } catch { }
                try { Coordinator.Dispose(); } catch { }
                try
                {
                    MainWindowInstance?.AllowRealClose();
                    MainWindowInstance?.Close();
                }
                catch { }
                Exit();
                Environment.Exit(0);
            });
        }
        else
        {
            try { _trayIconService?.Dispose(); } catch { }
            try { Coordinator.Dispose(); } catch { }
            Environment.Exit(0);
        }
    }
}

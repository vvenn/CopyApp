using CopyApp.Services;
using CopyApp.Views;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace CopyApp;

public sealed partial class MainWindow : Window
{
    private readonly AppCoordinator _coordinator;
    private bool _allowRealClose;

    public MainWindow(AppCoordinator coordinator)
    {
        _coordinator = coordinator;
        InitializeComponent();

        SystemBackdrop = new MicaBackdrop();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        AppWindow.Resize(new SizeInt32(720, 540));
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = 540;
            presenter.PreferredMinimumHeight = 420;
        }
        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "CopyApp.ico");
        if (File.Exists(iconPath))
        {
            AppWindow.SetIcon(iconPath);
        }

        // Pressing 'X' minimizes to system tray instead of exiting.
        AppWindow.Closing += AppWindow_Closing;

        _coordinator.Localization.LanguageChanged += (_, _) => DispatcherQueue.TryEnqueue(ApplyLocalizedLabels);
        _coordinator.SettingsChanged += (_, _) => DispatcherQueue.TryEnqueue(UpdateStatusPill);

        ApplyLocalizedLabels();
        UpdateStatusPill();

        NavView.SelectedItem = NavHistoryItem;
        NavView.ItemInvoked += NavView_ItemInvoked;
        ContentFrame.Navigate(typeof(HistoryPage));
    }

    public void AllowRealClose() => _allowRealClose = true;

    public void HideToTray()
    {
        AppWindow.Hide();
    }

    public void ShowFromTray()
    {
        AppWindow.Show();
        Activate();
    }

    private void AppWindow_Closing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (!_allowRealClose)
        {
            args.Cancel = true;
            AppWindow.Hide();
        }
    }

    private void ApplyLocalizedLabels()
    {
        var loc = _coordinator.Localization;
        Title = loc["App_Title"];
        NavHistoryItem.Content = loc["Nav_History"];
        NavAppListsItem.Content = loc["Nav_AppLists"];
        NavExclusionsItem.Content = loc["Nav_Exclusions"];
        NavSettingsItem.Content = loc["Nav_Settings"];
        NavAboutItem.Content = loc["Nav_About"];
        NavExitItem.Content = loc["Nav_Exit"];
        UpdateStatusPill();
    }

    private void UpdateStatusPill()
    {
        var loc = _coordinator.Localization;
        StatusText.Text = _coordinator.Settings.IsAutoCopyEnabled
            ? loc["App_Status_Active"]
            : loc["App_Status_Paused"];
    }

    private void NavView_ItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (args.InvokedItemContainer?.Tag is string tag && tag == "Exit")
        {
            if (Application.Current is App app)
            {
                app.ExitApplication();
            }
        }
    }

    private void NavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItemContainer?.Tag is not string tag || tag == "Exit")
        {
            return;
        }

        var pageType = tag switch
        {
            "History" => typeof(HistoryPage),
            "AppLists" => typeof(AppListsPage),
            "Exclusions" => typeof(ExclusionsPage),
            "Settings" => typeof(SettingsPage),
            "About" => typeof(AboutPage),
            _ => typeof(HistoryPage)
        };

        if (ContentFrame.CurrentSourcePageType != pageType)
        {
            ContentFrame.Navigate(pageType);
        }
    }
}

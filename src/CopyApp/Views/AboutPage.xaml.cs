using CopyApp.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;

namespace CopyApp.Views;

public sealed partial class AboutPage : Page
{
    private readonly AppCoordinator _coordinator = App.Coordinator;

    public AboutPage()
    {
        InitializeComponent();
        Loaded += AboutPage_Loaded;
        Unloaded += AboutPage_Unloaded;
    }

    private void AboutPage_Loaded(object sender, RoutedEventArgs e)
    {
        _coordinator.Localization.LanguageChanged += Localization_LanguageChanged;
        _coordinator.SettingsChanged += Coordinator_SettingsChanged;

        var logoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "Square150x150Logo.png");
        if (File.Exists(logoPath))
        {
            AppLogoImage.Source = new BitmapImage(new Uri(logoPath));
        }

        ApplyLocalization();
    }

    private void AboutPage_Unloaded(object sender, RoutedEventArgs e)
    {
        _coordinator.Localization.LanguageChanged -= Localization_LanguageChanged;
        _coordinator.SettingsChanged -= Coordinator_SettingsChanged;
    }

    private void Localization_LanguageChanged(object? sender, string e)
    {
        DispatcherQueue.TryEnqueue(ApplyLocalization);
    }

    private void Coordinator_SettingsChanged(object? sender, EventArgs e)
    {
        DispatcherQueue.TryEnqueue(ApplyLocalization);
    }

    private void ApplyLocalization()
    {
        var loc = _coordinator.Localization;
        TitleText.Text = loc["About_Title"];
        VersionBadgeText.Text = "v1.0.0";
        AppDescText.Text = loc["About_Description"];

        FeaturesTitleText.Text = loc["About_FeaturesTitle"];
        Feature1Text.Text = "• " + loc["About_Feature1"];
        Feature2Text.Text = "• " + loc["About_Feature2"];
        Feature3Text.Text = "• " + loc["About_Feature3"];
        Feature4Text.Text = "• " + loc["About_Feature4"];
        Feature5Text.Text = "• " + loc["About_Feature5"];

        SettingsGuideTitleText.Text = loc["About_SettingsGuideTitle"];
        SettingsGuideAutoCopyText.Text = "• " + loc["About_SettingsGuide_AutoCopy"];
        SettingsGuideListsText.Text = "• " + loc["About_SettingsGuide_Lists"];
        SettingsGuideExclusionsText.Text = "• " + loc["About_SettingsGuide_Exclusions"];
        SettingsGuideHistoryText.Text = "• " + loc["About_SettingsGuide_History"];
        SettingsGuideAppearanceText.Text = "• " + loc["About_SettingsGuide_Appearance"];
        SettingsGuideSystemText.Text = "• " + loc["About_SettingsGuide_System"];

        UsageTitleText.Text = loc["About_UsageTitle"];
        UsageDescText.Text = loc["About_UsageDesc"];

        TechTitleText.Text = loc["About_TechTitle"];
        TechStackText.Text = loc["About_TechStack"];
        TechDbText.Text = $"{loc["Settings_DatabasePathLabel"]}: {_coordinator.DatabasePath}";
    }
}

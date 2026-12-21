using System.Collections.ObjectModel;
using CopyApp.Core.Models;
using CopyApp.Core.Services;
using CopyApp.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace CopyApp.Views;

public sealed class AppRuleRowItem
{
    public long Id { get; init; }
    public string DisplayName { get; init; } = string.Empty;
    public string ProcessSubtitle { get; init; } = string.Empty;
    public string MoveButtonText { get; init; } = string.Empty;
    public string DeleteTooltip { get; init; } = string.Empty;
    public AppListType CurrentList { get; init; }
}

public sealed partial class AppListsPage : Page
{
    private readonly AppCoordinator _coordinator = App.Coordinator;
    private readonly ObservableCollection<AppRuleRowItem> _rows = new();
    private AppListType _selectedList = AppListType.Whitelist;
    private List<AppRule> _allRules = new();

    public AppListsPage()
    {
        InitializeComponent();
        AppsListView.ItemsSource = _rows;
        Loaded += AppListsPage_Loaded;
        Unloaded += AppListsPage_Unloaded;
    }

    private async void AppListsPage_Loaded(object sender, RoutedEventArgs e)
    {
        _coordinator.AppRulesChanged += Coordinator_AppRulesChanged;
        _coordinator.Localization.LanguageChanged += Localization_LanguageChanged;
        ApplyLocalization();
        await LoadRulesAsync();
    }

    private void AppListsPage_Unloaded(object sender, RoutedEventArgs e)
    {
        _coordinator.AppRulesChanged -= Coordinator_AppRulesChanged;
        _coordinator.Localization.LanguageChanged -= Localization_LanguageChanged;
    }

    private void Coordinator_AppRulesChanged(object? sender, EventArgs e)
    {
        DispatcherQueue.TryEnqueue(async () => await LoadRulesAsync());
    }

    private void Localization_LanguageChanged(object? sender, string e)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            ApplyLocalization();
            RefreshVisibleRows();
        });
    }

    private void ApplyLocalization()
    {
        var loc = _coordinator.Localization;
        TitleText.Text = loc["AppLists_Title"];
        SubtitleText.Text = loc["AppLists_Subtitle"];
        ScanAppsButtonText.Text = loc["AppLists_ScanButton"];
        AddAppButtonText.Text = loc["AppLists_AddButton"];
        SearchBox.PlaceholderText = loc["AppLists_SearchPlaceholder"];
        UpdateTabLabels();
    }

    private void UpdateTabLabels()
    {
        var loc = _coordinator.Localization;
        var whiteCount = _allRules.Count(r => r.ListType == AppListType.Whitelist);
        var blackCount = _allRules.Count(r => r.ListType == AppListType.Blacklist);
        WhitelistTabButton.Content = $"{loc["AppLists_WhitelistTab"]} ({whiteCount})";
        BlacklistTabButton.Content = $"{loc["AppLists_BlacklistTab"]} ({blackCount})";
    }

    private async Task LoadRulesAsync()
    {
        _allRules = (await _coordinator.AppRuleRepository.GetAllAsync()).ToList();
        UpdateTabLabels();
        RefreshVisibleRows();
    }

    private void RefreshVisibleRows()
    {
        var loc = _coordinator.Localization;
        var filter = SearchBox.Text?.Trim() ?? string.Empty;

        var filtered = _allRules
            .Where(r => r.ListType == _selectedList)
            .Where(r => string.IsNullOrEmpty(filter) ||
                        r.DisplayName.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                        r.ProcessName.Contains(filter, StringComparison.OrdinalIgnoreCase));

        _rows.Clear();
        foreach (var rule in filtered)
        {
            _rows.Add(new AppRuleRowItem
            {
                Id = rule.Id,
                DisplayName = rule.DisplayName,
                ProcessSubtitle = string.IsNullOrWhiteSpace(rule.ExecutablePath)
                    ? $"{rule.ProcessName}.exe"
                    : $"{rule.ProcessName}.exe  •  {rule.ExecutablePath}",
                MoveButtonText = rule.ListType == AppListType.Whitelist
                    ? loc["AppLists_MoveToBlacklist"]
                    : loc["AppLists_MoveToWhitelist"],
                DeleteTooltip = loc["Common_Delete"],
                CurrentList = rule.ListType
            });
        }

        EmptyListText.Text = _selectedList == AppListType.Whitelist
            ? loc["AppLists_EmptyWhitelist"]
            : loc["AppLists_EmptyBlacklist"];
        EmptyListText.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        AppsListView.Visibility = _rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void WhitelistTabButton_Click(object sender, RoutedEventArgs e)
    {
        _selectedList = AppListType.Whitelist;
        WhitelistTabButton.IsChecked = true;
        BlacklistTabButton.IsChecked = false;
        RefreshVisibleRows();
    }

    private void BlacklistTabButton_Click(object sender, RoutedEventArgs e)
    {
        _selectedList = AppListType.Blacklist;
        WhitelistTabButton.IsChecked = false;
        BlacklistTabButton.IsChecked = true;
        RefreshVisibleRows();
    }

    private void SearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        RefreshVisibleRows();
    }

    private async void ScanAppsButton_Click(object sender, RoutedEventArgs e)
    {
        ScanAppsButton.IsEnabled = false;
        ScanProgress.Visibility = Visibility.Visible;
        try
        {
            var added = await _coordinator.ScanInstalledAppsIntoWhitelistAsync();
            ScanNoticeBar.Message = _coordinator.Localization.Format("AppLists_ScanResult", added);
            ScanNoticeBar.IsOpen = true;
            await LoadRulesAsync();
        }
        finally
        {
            ScanProgress.Visibility = Visibility.Collapsed;
            ScanAppsButton.IsEnabled = true;
        }
    }

    private async void AddAppButton_Click(object sender, RoutedEventArgs e)
    {
        var loc = _coordinator.Localization;
        var procBox = new TextBox { Header = loc["AppLists_ProcessNameLabel"], PlaceholderText = "notepad.exe" };
        var nameBox = new TextBox { Header = loc["AppLists_DisplayNameLabel"], PlaceholderText = "Notepad" };
        var listCombo = new ComboBox
        {
            Header = loc["AppLists_TargetListLabel"],
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = new[] { loc["AppLists_WhitelistTab"], loc["AppLists_BlacklistTab"] },
            SelectedIndex = _selectedList == AppListType.Whitelist ? 0 : 1
        };

        var panel = new StackPanel { Spacing = 12, MinWidth = 340 };
        panel.Children.Add(procBox);
        panel.Children.Add(nameBox);
        panel.Children.Add(listCombo);

        var dialog = new ContentDialog
        {
            Title = loc["AppLists_AddDialogTitle"],
            Content = panel,
            PrimaryButtonText = loc["Common_Add"],
            CloseButtonText = loc["Common_Cancel"],
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            var normalized = AppListEvaluator.NormalizeProcessName(procBox.Text);
            if (!string.IsNullOrWhiteSpace(normalized))
            {
                var display = string.IsNullOrWhiteSpace(nameBox.Text) ? normalized : nameBox.Text.Trim();
                var target = listCombo.SelectedIndex == 1 ? AppListType.Blacklist : AppListType.Whitelist;
                await _coordinator.AppRuleRepository.UpsertAsync(normalized, display, target);
                _coordinator.NotifyAppRulesChanged();
                await LoadRulesAsync();
            }
        }
    }

    private async void MoveAppButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: long id })
        {
            var rule = _allRules.FirstOrDefault(r => r.Id == id);
            if (rule is not null)
            {
                var target = rule.ListType == AppListType.Whitelist
                    ? AppListType.Blacklist
                    : AppListType.Whitelist;
                await _coordinator.AppRuleRepository.MoveToListAsync(id, target);
                _coordinator.NotifyAppRulesChanged();
                await LoadRulesAsync();
            }
        }
    }

    private async void DeleteAppButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: long id })
        {
            await _coordinator.AppRuleRepository.DeleteAsync(id);
            _coordinator.NotifyAppRulesChanged();
            await LoadRulesAsync();
        }
    }
}

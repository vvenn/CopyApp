using System.Collections.ObjectModel;
using CopyApp.Core.Models;
using CopyApp.Core.Services;
using CopyApp.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace CopyApp.Views;

public sealed class ExclusionRuleRowItem
{
    public long Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public string Pattern { get; init; } = string.Empty;
    public string MatchTypeLabel { get; init; } = string.Empty;
    public bool IsEnabled { get; init; }
    public string DeleteTooltip { get; init; } = string.Empty;
}

public sealed partial class ExclusionsPage : Page
{
    private readonly AppCoordinator _coordinator = App.Coordinator;
    private readonly ObservableCollection<ExclusionRuleRowItem> _rows = new();
    private bool _isLoading;

    public ExclusionsPage()
    {
        InitializeComponent();
        RulesListView.ItemsSource = _rows;
        Loaded += ExclusionsPage_Loaded;
        Unloaded += ExclusionsPage_Unloaded;
    }

    private async void ExclusionsPage_Loaded(object sender, RoutedEventArgs e)
    {
        _coordinator.ExclusionRulesChanged += Coordinator_ExclusionRulesChanged;
        _coordinator.Localization.LanguageChanged += Localization_LanguageChanged;
        ApplyLocalization();
        await LoadAsync();
    }

    private void ExclusionsPage_Unloaded(object sender, RoutedEventArgs e)
    {
        _coordinator.ExclusionRulesChanged -= Coordinator_ExclusionRulesChanged;
        _coordinator.Localization.LanguageChanged -= Localization_LanguageChanged;
    }

    private void Coordinator_ExclusionRulesChanged(object? sender, EventArgs e)
    {
        DispatcherQueue.TryEnqueue(async () => await LoadAsync());
    }

    private void Localization_LanguageChanged(object? sender, string e)
    {
        DispatcherQueue.TryEnqueue(async () =>
        {
            ApplyLocalization();
            await LoadAsync();
        });
    }

    private void ApplyLocalization()
    {
        var loc = _coordinator.Localization;
        TitleText.Text = loc["Exclusions_Title"];
        SubtitleText.Text = loc["Exclusions_Subtitle"];
        AddRuleButtonText.Text = loc["Exclusions_AddButton"];
        PasswordGuardTitleText.Text = loc["Exclusions_PasswordGuardTitle"];
        PasswordGuardDescText.Text = loc["Exclusions_PasswordGuardDesc"];
        EmptyTitleText.Text = loc["Exclusions_EmptyTitle"];
        EmptySubtitleText.Text = loc["Exclusions_EmptySubtitle"];
    }

    private async Task LoadAsync()
    {
        _isLoading = true;
        try
        {
            PasswordGuardSwitch.IsOn = _coordinator.Settings.BlockPasswordFields;
            var rules = await _coordinator.ExclusionRuleRepository.GetAllAsync();
            var loc = _coordinator.Localization;

            _rows.Clear();
            foreach (var rule in rules)
            {
                var matchLabel = rule.MatchType switch
                {
                    ExclusionMatchType.Exact => loc["Exclusions_MatchExact"],
                    ExclusionMatchType.Regex => loc["Exclusions_MatchRegex"],
                    _ => loc["Exclusions_MatchContains"]
                };

                _rows.Add(new ExclusionRuleRowItem
                {
                    Id = rule.Id,
                    Name = rule.Name,
                    Pattern = rule.Pattern,
                    MatchTypeLabel = matchLabel,
                    IsEnabled = rule.IsEnabled,
                    DeleteTooltip = loc["Common_Delete"]
                });
            }

            EmptyPanel.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            RulesListView.Visibility = _rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        finally
        {
            _isLoading = false;
        }
    }

    private async void PasswordGuardSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_isLoading)
        {
            return;
        }

        var s = _coordinator.Settings;
        s.BlockPasswordFields = PasswordGuardSwitch.IsOn;
        await _coordinator.SaveSettingsAsync(s);
    }

    private async void AddRuleButton_Click(object sender, RoutedEventArgs e)
    {
        var loc = _coordinator.Localization;
        var nameBox = new TextBox { Header = loc["Exclusions_NameLabel"] };
        var patternBox = new TextBox { Header = loc["Exclusions_PatternLabel"] };
        var matchCombo = new ComboBox
        {
            Header = loc["Exclusions_MatchTypeLabel"],
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = new[]
            {
                loc["Exclusions_MatchContains"],
                loc["Exclusions_MatchExact"],
                loc["Exclusions_MatchRegex"]
            },
            SelectedIndex = 0
        };
        var caseCheck = new CheckBox { Content = loc["Exclusions_CaseSensitive"] };
        var errorText = new TextBlock
        {
            Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.IndianRed),
            Visibility = Visibility.Collapsed,
            TextWrapping = TextWrapping.Wrap
        };

        var panel = new StackPanel { Spacing = 12, MinWidth = 360 };
        panel.Children.Add(nameBox);
        panel.Children.Add(patternBox);
        panel.Children.Add(matchCombo);
        panel.Children.Add(caseCheck);
        panel.Children.Add(errorText);

        var dialog = new ContentDialog
        {
            Title = loc["Exclusions_DialogTitle"],
            Content = panel,
            PrimaryButtonText = loc["Common_Add"],
            CloseButtonText = loc["Common_Cancel"],
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };

        dialog.PrimaryButtonClick += (_, args) =>
        {
            var pattern = patternBox.Text;
            if (string.IsNullOrWhiteSpace(pattern))
            {
                args.Cancel = true;
                return;
            }

            if (matchCombo.SelectedIndex == 2 && !ExclusionEvaluator.TryValidateRegex(pattern, out var err))
            {
                errorText.Text = $"{loc["Exclusions_InvalidRegex"]}: {err}";
                errorText.Visibility = Visibility.Visible;
                args.Cancel = true;
            }
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            var matchType = matchCombo.SelectedIndex switch
            {
                1 => ExclusionMatchType.Exact,
                2 => ExclusionMatchType.Regex,
                _ => ExclusionMatchType.Contains
            };

            await _coordinator.ExclusionRuleRepository.AddAsync(
                nameBox.Text,
                patternBox.Text,
                matchType,
                isCaseSensitive: caseCheck.IsChecked == true,
                isEnabled: true);

            _coordinator.NotifyExclusionRulesChanged();
            await LoadAsync();
        }
    }

    private async void RuleToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_isLoading)
        {
            return;
        }

        if (sender is ToggleSwitch { Tag: long id } sw)
        {
            await _coordinator.ExclusionRuleRepository.SetEnabledAsync(id, sw.IsOn);
            _coordinator.NotifyExclusionRulesChanged();
        }
    }

    private async void DeleteRuleButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: long id })
        {
            await _coordinator.ExclusionRuleRepository.DeleteAsync(id);
            _coordinator.NotifyExclusionRulesChanged();
            await LoadAsync();
        }
    }
}

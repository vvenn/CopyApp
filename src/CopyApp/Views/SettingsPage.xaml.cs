using CopyApp.Core.Models;
using CopyApp.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace CopyApp.Views;

public sealed partial class SettingsPage : Page
{
    private static readonly int[] RetentionDayOptions = { 1, 7, 30, 90, 365, 0 };

    private readonly AppCoordinator _coordinator = App.Coordinator;
    private bool _isBinding;
    private bool _isSavingSelf;

    public SettingsPage()
    {
        InitializeComponent();
        Loaded += SettingsPage_Loaded;
        Unloaded += SettingsPage_Unloaded;
    }

    private void SettingsPage_Loaded(object sender, RoutedEventArgs e)
    {
        _coordinator.Localization.LanguageChanged += Localization_LanguageChanged;
        _coordinator.SettingsChanged += Coordinator_SettingsChanged;
        BindAll();
    }

    private void SettingsPage_Unloaded(object sender, RoutedEventArgs e)
    {
        _coordinator.Localization.LanguageChanged -= Localization_LanguageChanged;
        _coordinator.SettingsChanged -= Coordinator_SettingsChanged;
    }

    private void Localization_LanguageChanged(object? sender, string e)
    {
        DispatcherQueue.TryEnqueue(BindAll);
    }

    private void Coordinator_SettingsChanged(object? sender, EventArgs e)
    {
        if (_isSavingSelf) return;
        DispatcherQueue.TryEnqueue(BindAll);
    }

    private async Task SaveFromUiAsync()
    {
        _isSavingSelf = true;
        try
        {
            await _coordinator.SaveSettingsAsync(_coordinator.Settings);
        }
        finally
        {
            _isSavingSelf = false;
        }
    }

    private void BindAll()
    {
        _isBinding = true;
        try
        {
            var loc = _coordinator.Localization;
            var s = _coordinator.Settings;

            TitleText.Text = loc["Settings_Title"];
            AutoCopySectionTitle.Text = loc["Settings_Section_AutoCopy"];
            AutoCopyToggleLabel.Text = loc["Settings_AutoCopyToggle"];
            AutoCopySwitch.IsOn = s.IsAutoCopyEnabled;

            DelayTitleText.Text = loc["Settings_DelayTitle"];
            DelaySlider.Value = s.SelectionDelayMs;
            DelayValueBadge.Text = $"{s.SelectionDelayMs} ms";
            DelayDescText.Text = loc.Format("Settings_DelayDesc", s.SelectionDelayMs);

            PolicyTitleText.Text = loc["Settings_PolicyTitle"];
            PolicyCombo.ItemsSource = new[]
            {
                loc["Settings_PolicyWhitelistOnly"],
                loc["Settings_PolicyAllowExceptBlack"]
            };
            PolicyCombo.SelectedIndex = s.ListPolicyMode == AppListPolicyMode.WhitelistOnly ? 0 : 1;

            TerminalGuardTitleText.Text = loc["Settings_TerminalGuardTitle"];
            TerminalGuardDescText.Text = loc["Settings_TerminalGuardDesc"];
            TerminalGuardSwitch.IsOn = s.TerminalUiaOnly;

            HistorySectionTitle.Text = loc["Settings_Section_History"];
            RetentionTitleText.Text = loc["Settings_RetentionTitle"];
            RetentionDescText.Text = loc["Settings_RetentionDesc"];
            RetentionCombo.ItemsSource = new[]
            {
                loc["Settings_Retention_1Day"],
                loc["Settings_Retention_7Days"],
                loc["Settings_Retention_30Days"],
                loc["Settings_Retention_90Days"],
                loc["Settings_Retention_365Days"],
                loc["Settings_Retention_Forever"]
            };
            var retentionIdx = Array.IndexOf(RetentionDayOptions, s.RetentionDays);
            RetentionCombo.SelectedIndex = retentionIdx >= 0 ? retentionIdx : 2;
            CleanupNowButton.Content = loc["Settings_CleanupNow"];
            MoveDbButton.Content = loc["Settings_MoveDbButton"];
            DbPathLabelText.Text = loc["Settings_DatabasePathLabel"];
            DbPathValueText.Text = _coordinator.DatabasePath;

            AppearanceSectionTitle.Text = loc["Settings_Section_Appearance"];
            ThemeTitleText.Text = loc["Settings_ThemeTitle"];
            ThemeCombo.ItemsSource = new[]
            {
                loc["Settings_Theme_System"],
                loc["Settings_Theme_Light"],
                loc["Settings_Theme_Dark"]
            };
            ThemeCombo.SelectedIndex = s.ThemeMode switch
            {
                AppThemeMode.Light => 1,
                AppThemeMode.Dark => 2,
                _ => 0
            };

            LanguageTitleText.Text = loc["Settings_LanguageTitle"];
            LanguageCombo.ItemsSource = LocalizationService.SupportedLanguages.Select(l => l.NativeName).ToList();
            var langIdx = LocalizationService.SupportedLanguages
                .Select((l, idx) => (l, idx))
                .FirstOrDefault(x => x.l.Tag.Equals(s.Language, StringComparison.OrdinalIgnoreCase)).idx;
            LanguageCombo.SelectedIndex = langIdx;

            SystemSectionTitle.Text = loc["Settings_Section_System"];
            StartupTitleText.Text = loc["Settings_StartupTitle"];
            StartupDescText.Text = loc["Settings_StartupDesc"];
            StartupSwitch.IsOn = s.RunAtStartup;
            StartMinimizedTitleText.Text = loc["Settings_StartMinimizedTitle"];
            StartMinimizedSwitch.IsOn = s.StartMinimizedToTray;
            CloseBehaviorNoteText.Text = loc["Settings_CloseBehaviorNote"];
        }
        finally
        {
            _isBinding = false;
        }
    }

    private async void AutoCopySwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_isBinding) return;
        _coordinator.Settings.IsAutoCopyEnabled = AutoCopySwitch.IsOn;
        await SaveFromUiAsync();
    }

    private async void DelaySlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_isBinding) return;
        var delay = (int)Math.Round(e.NewValue);
        DelayValueBadge.Text = $"{delay} ms";
        DelayDescText.Text = _coordinator.Localization.Format("Settings_DelayDesc", delay);
        _coordinator.Settings.SelectionDelayMs = delay;
        await SaveFromUiAsync();
    }

    private async void PolicyCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isBinding || PolicyCombo.SelectedIndex < 0) return;
        _coordinator.Settings.ListPolicyMode = PolicyCombo.SelectedIndex == 0
            ? AppListPolicyMode.WhitelistOnly
            : AppListPolicyMode.AllowAllExceptBlacklist;
        await SaveFromUiAsync();
    }

    private async void TerminalGuardSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_isBinding) return;
        _coordinator.Settings.TerminalUiaOnly = TerminalGuardSwitch.IsOn;
        await SaveFromUiAsync();
    }

    private async void RetentionCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isBinding || RetentionCombo.SelectedIndex < 0) return;
        _coordinator.Settings.RetentionDays = RetentionDayOptions[RetentionCombo.SelectedIndex];
        await SaveFromUiAsync();
    }

    private async void CleanupNowButton_Click(object sender, RoutedEventArgs e)
    {
        var deleted = await _coordinator.RunRetentionCleanupNowAsync();
        CleanupNoticeBar.Severity = InfoBarSeverity.Success;
        CleanupNoticeBar.Message = _coordinator.Localization.Format("Settings_CleanupDone", deleted);
        CleanupNoticeBar.IsOpen = true;
    }

    private async void MoveDbButton_Click(object sender, RoutedEventArgs e)
    {
        var loc = _coordinator.Localization;
        var picker = new Windows.Storage.Pickers.FolderPicker
        {
            SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary
        };
        picker.FileTypeFilter.Add("*");

        if (App.MainWindowInstance is not null)
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindowInstance);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
        }

        var folder = await picker.PickSingleFolderAsync();
        if (folder is null)
        {
            return;
        }

        MoveDbButton.IsEnabled = false;
        try
        {
            var oldPath = Path.GetFullPath(_coordinator.DatabasePath);
            var newPath = await _coordinator.MoveDatabaseToFolderAsync(folder.Path);
            DbPathValueText.Text = newPath;

            if (string.Equals(oldPath, newPath, StringComparison.OrdinalIgnoreCase))
            {
                CleanupNoticeBar.Severity = InfoBarSeverity.Informational;
                CleanupNoticeBar.Message = loc["Settings_MoveDbSameFolder"];
            }
            else
            {
                CleanupNoticeBar.Severity = InfoBarSeverity.Success;
                CleanupNoticeBar.Message = loc.Format("Settings_MoveDbSuccess", newPath);
            }
            CleanupNoticeBar.IsOpen = true;
        }
        catch (Exception ex)
        {
            CleanupNoticeBar.Severity = InfoBarSeverity.Error;
            CleanupNoticeBar.Message = loc.Format("Settings_MoveDbError", ex.Message);
            CleanupNoticeBar.IsOpen = true;
        }
        finally
        {
            MoveDbButton.IsEnabled = true;
        }
    }

    private async void ThemeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isBinding || ThemeCombo.SelectedIndex < 0) return;
        _coordinator.Settings.ThemeMode = ThemeCombo.SelectedIndex switch
        {
            1 => AppThemeMode.Light,
            2 => AppThemeMode.Dark,
            _ => AppThemeMode.System
        };
        await SaveFromUiAsync();
    }

    private async void LanguageCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isBinding || LanguageCombo.SelectedIndex < 0) return;
        _coordinator.Settings.Language = LocalizationService.SupportedLanguages[LanguageCombo.SelectedIndex].Tag;
        await SaveFromUiAsync();
    }

    private async void StartupSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_isBinding) return;
        _coordinator.Settings.RunAtStartup = StartupSwitch.IsOn;
        await SaveFromUiAsync();
    }

    private async void StartMinimizedSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_isBinding) return;
        _coordinator.Settings.StartMinimizedToTray = StartMinimizedSwitch.IsOn;
        await SaveFromUiAsync();
    }
}

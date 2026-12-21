using System.Collections.ObjectModel;
using CopyApp.Core.Models;
using CopyApp.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace CopyApp.Views;

public sealed class HistoryRowItem
{
    public long Id { get; init; }
    public ClipboardItem Source { get; init; } = null!;
    public string PreviewText { get; init; } = string.Empty;
    public string AppLabel { get; init; } = string.Empty;
    public string TimestampLabel { get; init; } = string.Empty;
    public string PinGlyph { get; init; } = "\uE718";
    public string CopyTooltip { get; init; } = string.Empty;
    public string PinTooltip { get; init; } = string.Empty;
    public string DeleteTooltip { get; init; } = string.Empty;
}

public sealed partial class HistoryPage : Page
{
    private readonly AppCoordinator _coordinator = App.Coordinator;
    private readonly ObservableCollection<HistoryRowItem> _items = new();
    private CancellationTokenSource? _noticeCts;

    public HistoryPage()
    {
        InitializeComponent();
        HistoryListView.ItemsSource = _items;

        Loaded += HistoryPage_Loaded;
        Unloaded += HistoryPage_Unloaded;
    }

    private async void HistoryPage_Loaded(object sender, RoutedEventArgs e)
    {
        _coordinator.HistoryChanged += Coordinator_HistoryChanged;
        _coordinator.Localization.LanguageChanged += Localization_LanguageChanged;
        ApplyLocalization();
        await LoadItemsAsync();
    }

    private void HistoryPage_Unloaded(object sender, RoutedEventArgs e)
    {
        _coordinator.HistoryChanged -= Coordinator_HistoryChanged;
        _coordinator.Localization.LanguageChanged -= Localization_LanguageChanged;
        _noticeCts?.Cancel();
    }

    private void Coordinator_HistoryChanged(object? sender, EventArgs e)
    {
        DispatcherQueue.TryEnqueue(async () => await LoadItemsAsync());
    }

    private void Localization_LanguageChanged(object? sender, string e)
    {
        DispatcherQueue.TryEnqueue(async () =>
        {
            ApplyLocalization();
            await LoadItemsAsync();
        });
    }

    private void ApplyLocalization()
    {
        var loc = _coordinator.Localization;
        TitleText.Text = loc["History_Title"];
        ClearAllButtonText.Text = loc["History_ClearAll"];
        SearchBox.PlaceholderText = loc["History_SearchPlaceholder"];
        EmptyTitleText.Text = loc["History_EmptyTitle"];
        EmptySubtitleText.Text = loc["History_EmptySubtitle"];
    }

    private async Task LoadItemsAsync()
    {
        var query = SearchBox.Text;
        var results = await _coordinator.HistoryRepository.SearchAsync(query, limit: 250);
        var loc = _coordinator.Localization;

        _items.Clear();
        foreach (var item in results)
        {
            var appDisplay = !string.IsNullOrWhiteSpace(item.SourceAppDisplayName)
                ? item.SourceAppDisplayName
                : (!string.IsNullOrWhiteSpace(item.SourceProcessName) ? item.SourceProcessName : loc["History_UnknownApp"]);

            _items.Add(new HistoryRowItem
            {
                Id = item.Id,
                Source = item,
                PreviewText = item.Content.Length > 280 ? item.Content[..280] + "…" : item.Content,
                AppLabel = appDisplay,
                TimestampLabel = item.LastUsedAtUtc.ToLocalTime().ToString("g"),
                PinGlyph = item.IsPinned ? "\uE77A" : "\uE718",
                CopyTooltip = loc["History_CopyButton"],
                PinTooltip = loc["History_PinTooltip"],
                DeleteTooltip = loc["History_DeleteTooltip"]
            });
        }

        EmptyStatePanel.Visibility = _items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        HistoryListView.Visibility = _items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void SearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        await LoadItemsAsync();
    }

    private async void HistoryListView_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is HistoryRowItem row)
        {
            await CopyRowAsync(row);
        }
    }

    private async void CopyItemButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: long id })
        {
            var row = _items.FirstOrDefault(x => x.Id == id);
            if (row is not null)
            {
                await CopyRowAsync(row);
            }
        }
    }

    private async Task CopyRowAsync(HistoryRowItem row)
    {
        await _coordinator.CopyHistoryItemToClipboardAsync(row.Source);
        ShowNotice(_coordinator.Localization["History_CopiedNotice"]);
    }

    private async void PinItemButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: long id })
        {
            var row = _items.FirstOrDefault(x => x.Id == id);
            if (row is not null)
            {
                await _coordinator.HistoryRepository.SetPinnedAsync(id, !row.Source.IsPinned);
                _coordinator.NotifyHistoryChanged();
            }
        }
    }

    private async void DeleteItemButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: long id })
        {
            await _coordinator.HistoryRepository.DeleteAsync(id);
            _coordinator.NotifyHistoryChanged();
        }
    }

    private async void ClearAllButton_Click(object sender, RoutedEventArgs e)
    {
        var loc = _coordinator.Localization;
        var dialog = new ContentDialog
        {
            Title = loc["History_ClearDialogTitle"],
            Content = loc["History_ClearDialogContent"],
            PrimaryButtonText = loc["Common_Confirm"],
            CloseButtonText = loc["Common_Cancel"],
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await _coordinator.HistoryRepository.ClearAllAsync(keepPinned: true);
            _coordinator.NotifyHistoryChanged();
        }
    }

    private void ShowNotice(string message)
    {
        _noticeCts?.Cancel();
        _noticeCts = new CancellationTokenSource();
        var token = _noticeCts.Token;

        NoticeBar.Message = message;
        NoticeBar.IsOpen = true;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(2200, token);
                DispatcherQueue.TryEnqueue(() => NoticeBar.IsOpen = false);
            }
            catch (OperationCanceledException)
            {
            }
        });
    }
}

using System.Drawing;
using CommunityToolkit.Mvvm.Input;
using CopyApp.Core.Models;
using CopyApp.Core.Services;
using CopyApp.Services;
using H.NotifyIcon;
using H.NotifyIcon.Core;
using Microsoft.UI.Xaml.Controls;

namespace CopyApp.Platform;

/// <summary>
/// Manages the persistent Windows system tray icon and its dynamic context menu,
/// displaying the last 5 copied history entries (short preview) plus quick controls and Exit.
/// </summary>
public sealed class TrayIconService : IDisposable
{
    private readonly LocalizationService _loc;
    private readonly Action _onOpenRequested;
    private readonly Action _onExitRequested;
    private readonly Func<Task> _onToggleAutoCopyRequested;
    private readonly Func<ClipboardItem, Task> _onHistoryItemClicked;

    private TaskbarIcon? _trayIcon;
    private Icon? _loadedIcon;
    private IntPtr _hIcon = IntPtr.Zero;
    private bool _disposed;

    public TrayIconService(
        LocalizationService localizationService,
        Action onOpenRequested,
        Action onExitRequested,
        Func<Task> onToggleAutoCopyRequested,
        Func<ClipboardItem, Task> onHistoryItemClicked)
    {
        _loc = localizationService;
        _onOpenRequested = onOpenRequested;
        _onExitRequested = onExitRequested;
        _onToggleAutoCopyRequested = onToggleAutoCopyRequested;
        _onHistoryItemClicked = onHistoryItemClicked;
    }

    public void Initialize()
    {
        if (_trayIcon is not null)
        {
            return;
        }

        _trayIcon = new TaskbarIcon
        {
            ToolTipText = "CopyApp",
            ContextMenuMode = ContextMenuMode.PopupMenu,
            NoLeftClickDelay = true,
            LeftClickCommand = new RelayCommand(_onOpenRequested),
            DoubleClickCommand = new RelayCommand(_onOpenRequested)
        };

        LoadTrayIconFromAssets();
        _trayIcon.ForceCreate(enablesEfficiencyMode: false);

        if (_loadedIcon is not null)
        {
            _trayIcon.UpdateIcon(_loadedIcon);
        }
    }

    private void LoadTrayIconFromAssets()
    {
        if (_trayIcon is null)
        {
            return;
        }

        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "CopyApp.ico");
        if (!File.Exists(iconPath))
        {
            return;
        }

        try
        {
            _loadedIcon = new Icon(iconPath, 32, 32);
            _trayIcon.Icon = _loadedIcon;
        }
        catch
        {
            // Fallback to Win32 LoadImage if System.Drawing.Icon constructor fails.
            _hIcon = NativeMethods.LoadImage(
                IntPtr.Zero,
                iconPath,
                NativeMethods.IMAGE_ICON,
                32,
                32,
                NativeMethods.LR_LOADFROMFILE);

            if (_hIcon != IntPtr.Zero)
            {
                _loadedIcon = Icon.FromHandle(_hIcon);
                _trayIcon.Icon = _loadedIcon;
            }
        }
    }

    public void UpdateMenu(IReadOnlyList<ClipboardItem> recentItems, bool isAutoCopyEnabled, int previewLength)
    {
        if (_trayIcon is null || _disposed)
        {
            return;
        }

        _trayIcon.ToolTipText = isAutoCopyEnabled
            ? _loc["Tray_Tooltip_Active"]
            : _loc["Tray_Tooltip_Paused"];

        var flyout = new MenuFlyout();

        var headerItem = new MenuFlyoutItem
        {
            Text = _loc["Tray_RecentHeader"],
            IsEnabled = false
        };
        flyout.Items.Add(headerItem);

        if (recentItems.Count == 0)
        {
            flyout.Items.Add(new MenuFlyoutItem
            {
                Text = _loc["Tray_HistoryEmpty"],
                IsEnabled = false
            });
        }
        else
        {
            for (var i = 0; i < recentItems.Count; i++)
            {
                var item = recentItems[i];
                var shortText = TextPreviewFormatter.Format(item.Content, previewLength);
                var menuItem = new MenuFlyoutItem
                {
                    Text = $"{i + 1}. {shortText}",
                    Command = new AsyncRelayCommand(() => _onHistoryItemClicked(item))
                };
                flyout.Items.Add(menuItem);
            }
        }

        flyout.Items.Add(new MenuFlyoutSeparator());

        var toggleItem = new ToggleMenuFlyoutItem
        {
            Text = _loc["Tray_AutoCopyEnabled"],
            IsChecked = isAutoCopyEnabled,
            Command = new AsyncRelayCommand(_onToggleAutoCopyRequested)
        };
        flyout.Items.Add(toggleItem);

        var openItem = new MenuFlyoutItem
        {
            Text = _loc["Tray_OpenApp"],
            Command = new RelayCommand(_onOpenRequested)
        };
        flyout.Items.Add(openItem);

        flyout.Items.Add(new MenuFlyoutSeparator());

        var exitItem = new MenuFlyoutItem
        {
            Text = _loc["Tray_Exit"],
            Command = new RelayCommand(_onExitRequested)
        };
        flyout.Items.Add(exitItem);

        _trayIcon.ContextFlyout = flyout;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _trayIcon?.Dispose();
        _trayIcon = null;
        _loadedIcon?.Dispose();
        _loadedIcon = null;
        if (_hIcon != IntPtr.Zero)
        {
            NativeMethods.DestroyIcon(_hIcon);
            _hIcon = IntPtr.Zero;
        }
    }
}

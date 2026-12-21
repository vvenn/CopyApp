using CopyApp.Core.Models;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace CopyApp.Services;

public sealed class ThemeService
{
    private readonly UISettings _uiSettings = new();
    private Window? _window;
    private AppThemeMode _currentMode = AppThemeMode.System;

    public AppThemeMode CurrentMode => _currentMode;

    public void AttachWindow(Window window)
    {
        _window = window;
        _uiSettings.ColorValuesChanged += OnSystemColorValuesChanged;
        ApplyTheme(_currentMode);
    }

    public void ApplyTheme(AppThemeMode mode)
    {
        _currentMode = mode;
        if (_window?.Content is not FrameworkElement root)
        {
            return;
        }

        root.RequestedTheme = mode switch
        {
            AppThemeMode.Light => ElementTheme.Light,
            AppThemeMode.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default
        };

        UpdateTitleBarColors();
    }

    private void OnSystemColorValuesChanged(UISettings sender, object args)
    {
        if (_currentMode != AppThemeMode.System || _window is null)
        {
            return;
        }

        _window.DispatcherQueue.TryEnqueue(UpdateTitleBarColors);
    }

    private void UpdateTitleBarColors()
    {
        if (_window is null || !AppWindowTitleBar.IsCustomizationSupported())
        {
            return;
        }

        var isDark = _currentMode switch
        {
            AppThemeMode.Dark => true,
            AppThemeMode.Light => false,
            _ => IsSystemDarkTheme()
        };

        var titleBar = _window.AppWindow.TitleBar;
        titleBar.ButtonBackgroundColor = Colors.Transparent;
        titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;

        if (isDark)
        {
            titleBar.ButtonForegroundColor = Colors.White;
            titleBar.ButtonHoverForegroundColor = Colors.White;
            titleBar.ButtonHoverBackgroundColor = Color.FromArgb(30, 255, 255, 255);
            titleBar.ButtonPressedForegroundColor = Colors.White;
            titleBar.ButtonPressedBackgroundColor = Color.FromArgb(50, 255, 255, 255);
            titleBar.ButtonInactiveForegroundColor = Color.FromArgb(160, 255, 255, 255);
        }
        else
        {
            titleBar.ButtonForegroundColor = Colors.Black;
            titleBar.ButtonHoverForegroundColor = Colors.Black;
            titleBar.ButtonHoverBackgroundColor = Color.FromArgb(20, 0, 0, 0);
            titleBar.ButtonPressedForegroundColor = Colors.Black;
            titleBar.ButtonPressedBackgroundColor = Color.FromArgb(40, 0, 0, 0);
            titleBar.ButtonInactiveForegroundColor = Color.FromArgb(140, 0, 0, 0);
        }
    }

    private bool IsSystemDarkTheme()
    {
        var bg = _uiSettings.GetColorValue(UIColorType.Background);
        return (5 * bg.G + 2 * bg.R + bg.B) < (8 * 128);
    }
}

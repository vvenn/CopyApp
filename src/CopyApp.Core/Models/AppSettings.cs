namespace CopyApp.Core.Models;

public sealed class AppSettings
{
    public bool IsAutoCopyEnabled { get; set; } = true;
    public int SelectionDelayMs { get; set; } = 500;
    public AppListPolicyMode ListPolicyMode { get; set; } = AppListPolicyMode.WhitelistOnly;
    /// <summary>
    /// Number of days to retain clipboard history. 0 means keep forever.
    /// </summary>
    public int RetentionDays { get; set; } = 30;
    public AppThemeMode ThemeMode { get; set; } = AppThemeMode.System;
    public string Language { get; set; } = "en-US";
    public bool RunAtStartup { get; set; } = true;
    public bool StartMinimizedToTray { get; set; } = true;
    public bool BlockPasswordFields { get; set; } = true;
    public bool TerminalUiaOnly { get; set; } = true;
    public int TrayHistoryCount { get; set; } = 5;
    public int TrayPreviewLength { get; set; } = 40;
    public int MinCopyLength { get; set; } = 1;
    public int MaxCopyLength { get; set; } = 100_000;
    public bool InitialAppScanCompleted { get; set; } = false;
}

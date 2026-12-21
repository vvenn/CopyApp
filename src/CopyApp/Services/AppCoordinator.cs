using CopyApp.Core.Data;
using CopyApp.Core.Models;
using CopyApp.Core.Services;
using CopyApp.Platform;
using Windows.Storage;

namespace CopyApp.Services;

/// <summary>
/// Central application coordinator owning repositories, live caches, selection monitoring,
/// hybrid capture, retention cleanup, startup registration, and notifications to UI & Tray.
/// </summary>
public sealed class AppCoordinator : IDisposable
{
    public string DatabasePath { get; private set; }
    public HistoryRepository HistoryRepository { get; private set; }
    public AppRuleRepository AppRuleRepository { get; private set; }
    public ExclusionRuleRepository ExclusionRuleRepository { get; private set; }
    public SettingsRepository SettingsRepository { get; private set; }
    public LocalizationService Localization { get; }
    public ThemeService Theme { get; }
    public StartupTaskService Startup { get; }
    public InstalledAppsDiscoveryService AppDiscovery { get; }

    private SqliteDatabaseInitializer _dbInitializer;
    private readonly SelectionDecisionEngine _decisionEngine;
    private readonly HybridTextCaptureService _captureService;
    private readonly GlobalSelectionMonitor _selectionMonitor;
    private RetentionCleanupService _retentionService;
    private readonly string? _bootstrapFolder;

    private AppSettings _settings = new();
    private List<AppRule> _cachedAppRules = new();
    private List<ExclusionRule> _cachedExclusionRules = new();
    private bool _disposed;

    public AppSettings Settings => _settings;

    public event EventHandler? HistoryChanged;
    public event EventHandler? AppRulesChanged;
    public event EventHandler? ExclusionRulesChanged;
    public event EventHandler? SettingsChanged;

    public AppCoordinator()
    {
        _bootstrapFolder = ResolveBootstrapFolder();
        DatabasePath = DatabasePathResolver.Resolve(_bootstrapFolder);
        var connStr = DatabasePathResolver.BuildConnectionString(DatabasePath);

        _dbInitializer = new SqliteDatabaseInitializer(connStr);
        HistoryRepository = new HistoryRepository(connStr);
        AppRuleRepository = new AppRuleRepository(connStr);
        ExclusionRuleRepository = new ExclusionRuleRepository(connStr);
        SettingsRepository = new SettingsRepository(connStr);

        Localization = new LocalizationService();
        Theme = new ThemeService();
        Startup = new StartupTaskService();
        AppDiscovery = new InstalledAppsDiscoveryService();

        _decisionEngine = new SelectionDecisionEngine();
        _captureService = new HybridTextCaptureService(_decisionEngine);
        _selectionMonitor = new GlobalSelectionMonitor(
            () => _settings.SelectionDelayMs,
            () => _settings.IsAutoCopyEnabled);
        _selectionMonitor.SelectionReady += OnSelectionReady;

        _retentionService = new RetentionCleanupService(
            HistoryRepository,
            () => _settings.RetentionDays);
        _retentionService.ItemsPurged += (_, _) => HistoryChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task InitializeAsync()
    {
        await _dbInitializer.InitializeAsync();
        _settings = await SettingsRepository.LoadAsync();

        Localization.SetLanguage(_settings.Language);
        Theme.ApplyTheme(_settings.ThemeMode);

        if (!_settings.InitialAppScanCompleted)
        {
            await ScanInstalledAppsIntoWhitelistAsync();
            _settings.InitialAppScanCompleted = true;
            await SettingsRepository.SaveAsync(_settings);
        }

        await RefreshCachesAsync();

        // Sync startup task state on first run if RunAtStartup is enabled by default.
        if (_settings.RunAtStartup)
        {
            var isEnabled = await Startup.IsEnabledAsync();
            if (!isEnabled)
            {
                await Startup.SetEnabledAsync(true);
            }
        }

        _retentionService.Start();
        _selectionMonitor.Start();
    }

    public async Task RefreshCachesAsync()
    {
        _cachedAppRules = (await AppRuleRepository.GetAllAsync()).ToList();
        _cachedExclusionRules = (await ExclusionRuleRepository.GetAllAsync()).ToList();
    }

    public async Task<int> ScanInstalledAppsIntoWhitelistAsync()
    {
        var discovered = await AppDiscovery.DiscoverInstalledAppsAsync();
        var tuples = discovered.Select(d => (d.ProcessName, d.DisplayName, d.ExecutablePath));
        var inserted = await AppRuleRepository.SeedDiscoveredAppsToWhitelistAsync(tuples);
        await RefreshCachesAsync();
        AppRulesChanged?.Invoke(this, EventArgs.Empty);
        return inserted;
    }

    public async Task SaveSettingsAsync(AppSettings updated)
    {
        _settings = updated;
        await SettingsRepository.SaveAsync(_settings);

        if (!string.Equals(Localization.CurrentLanguage, _settings.Language, StringComparison.OrdinalIgnoreCase))
        {
            Localization.SetLanguage(_settings.Language);
        }

        if (Theme.CurrentMode != _settings.ThemeMode)
        {
            Theme.ApplyTheme(_settings.ThemeMode);
        }

        var currentStartup = await Startup.IsEnabledAsync();
        if (currentStartup != _settings.RunAtStartup)
        {
            await Startup.SetEnabledAsync(_settings.RunAtStartup);
        }

        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task ToggleAutoCopyAsync()
    {
        _settings.IsAutoCopyEnabled = !_settings.IsAutoCopyEnabled;
        await SettingsRepository.SaveAsync(_settings);
        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task CopyHistoryItemToClipboardAsync(ClipboardItem item)
    {
        if (Win32ClipboardHelper.TrySetText(item.Content))
        {
            await HistoryRepository.TouchLastUsedAsync(item.Id);
            HistoryChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public async Task<int> RunRetentionCleanupNowAsync()
    {
        var deleted = await _retentionService.RunCleanupAsync();
        if (deleted > 0)
        {
            HistoryChanged?.Invoke(this, EventArgs.Empty);
        }
        return deleted;
    }

    public void NotifyAppRulesChanged()
    {
        _ = Task.Run(async () =>
        {
            await RefreshCachesAsync();
            AppRulesChanged?.Invoke(this, EventArgs.Empty);
        });
    }

    public void NotifyExclusionRulesChanged()
    {
        _ = Task.Run(async () =>
        {
            await RefreshCachesAsync();
            ExclusionRulesChanged?.Invoke(this, EventArgs.Empty);
        });
    }

    public void NotifyHistoryChanged() => HistoryChanged?.Invoke(this, EventArgs.Empty);

    private async void OnSelectionReady(object? sender, EventArgs e)
    {
        if (_disposed || !_settings.IsAutoCopyEnabled)
        {
            return;
        }

        try
        {
            var captured = await _captureService.TryCaptureAsync(
                _cachedAppRules,
                _cachedExclusionRules,
                _settings);

            if (captured is null)
            {
                return;
            }

            await HistoryRepository.AddOrBumpAsync(
                captured.Text,
                captured.ProcessName,
                captured.AppDisplayName,
                captured.WindowTitle,
                _settings.TrayPreviewLength);

            HistoryChanged?.Invoke(this, EventArgs.Empty);
        }
        catch
        {
            // Keep background hook pipeline resilient against transient OS/COM errors.
        }
    }

    public async Task<string> MoveDatabaseToFolderAsync(string targetFolder)
    {
        if (string.IsNullOrWhiteSpace(targetFolder))
        {
            throw new ArgumentException("Target folder is empty.", nameof(targetFolder));
        }

        Directory.CreateDirectory(targetFolder);
        var currentFullPath = Path.GetFullPath(DatabasePath);
        var newFullPath = Path.GetFullPath(Path.Combine(targetFolder, DatabasePathResolver.DefaultDatabaseFileName));

        if (string.Equals(currentFullPath, newFullPath, StringComparison.OrdinalIgnoreCase))
        {
            return currentFullPath;
        }

        _selectionMonitor.Stop();
        _retentionService.Dispose();

        try
        {
            // Flush WAL into the main SQLite file and release all pooled file handles.
            var oldConnStr = DatabasePathResolver.BuildConnectionString(currentFullPath);
            await using (var conn = new Microsoft.Data.Sqlite.SqliteConnection(oldConnStr))
            {
                await conn.OpenAsync();
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
                await cmd.ExecuteNonQueryAsync();
            }

            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            await Task.Delay(120);

            File.Copy(currentFullPath, newFullPath, overwrite: true);

            // Switch live repositories to the new database file.
            var newConnStr = DatabasePathResolver.BuildConnectionString(newFullPath);
            var newInitializer = new SqliteDatabaseInitializer(newConnStr);
            await newInitializer.InitializeAsync();

            _dbInitializer = newInitializer;
            HistoryRepository = new HistoryRepository(newConnStr);
            AppRuleRepository = new AppRuleRepository(newConnStr);
            ExclusionRuleRepository = new ExclusionRuleRepository(newConnStr);
            SettingsRepository = new SettingsRepository(newConnStr);
            DatabasePath = newFullPath;

            DatabasePathResolver.SaveCustomDatabasePath(newFullPath, _bootstrapFolder);

            // Clean up old DB files after confirming the new DB is active.
            foreach (var suffix in new[] { "", "-wal", "-shm" })
            {
                var oldFile = currentFullPath + suffix;
                if (File.Exists(oldFile))
                {
                    try { File.Delete(oldFile); } catch { }
                }
            }

            await RefreshCachesAsync();
            SettingsChanged?.Invoke(this, EventArgs.Empty);
            HistoryChanged?.Invoke(this, EventArgs.Empty);
            return newFullPath;
        }
        finally
        {
            _retentionService = new RetentionCleanupService(
                HistoryRepository,
                () => _settings.RetentionDays);
            _retentionService.ItemsPurged += (_, _) => HistoryChanged?.Invoke(this, EventArgs.Empty);
            _retentionService.Start();
            _selectionMonitor.Start();
        }
    }

    private static string? ResolveBootstrapFolder()
    {
        if (StartupTaskService.IsPackaged())
        {
            try
            {
                return ApplicationData.Current.LocalFolder.Path;
            }
            catch
            {
            }
        }

        return null;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _selectionMonitor.SelectionReady -= OnSelectionReady;
        _selectionMonitor.Dispose();
        _retentionService.Dispose();
    }
}

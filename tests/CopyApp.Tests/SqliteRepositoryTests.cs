using CopyApp.Core.Data;
using CopyApp.Core.Models;
using CopyApp.Core.Services;
using Xunit;

namespace CopyApp.Tests;

public sealed class SqliteRepositoryTests : IAsyncLifetime
{
    private readonly string _dbPath;
    private readonly string _connectionString;
    private readonly SqliteDatabaseInitializer _initializer;
    private readonly HistoryRepository _history;
    private readonly AppRuleRepository _appRules;
    private readonly ExclusionRuleRepository _exclusions;
    private readonly SettingsRepository _settings;

    public SqliteRepositoryTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"copyapp_test_{Guid.NewGuid():N}.db");
        _connectionString = DatabasePathResolver.BuildConnectionString(_dbPath);
        _initializer = new SqliteDatabaseInitializer(_connectionString);
        _history = new HistoryRepository(_connectionString);
        _appRules = new AppRuleRepository(_connectionString);
        _exclusions = new ExclusionRuleRepository(_connectionString);
        _settings = new SettingsRepository(_connectionString);
    }

    public async Task InitializeAsync()
    {
        await _initializer.InitializeAsync();
    }

    public Task DisposeAsync()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath))
        {
            try { File.Delete(_dbPath); } catch { }
        }
        return Task.CompletedTask;
    }

    [Fact]
    public async Task History_DeduplicatesAndReturnsTop5Recent()
    {
        var baseTime = DateTimeOffset.UtcNow.AddMinutes(-20);
        for (var i = 1; i <= 7; i++)
        {
            await _history.AddOrBumpAsync($"Item #{i}\nsecond line", "notepad", "Notepad", "Doc", 40, baseTime.AddMinutes(i));
        }

        // Re-copy Item #1 — should bump to top instead of creating duplicate
        await _history.AddOrBumpAsync("Item #1\nsecond line", "notepad", "Notepad", "Doc", 40, baseTime.AddMinutes(15));

        var recent5 = await _history.GetRecentAsync(5);
        Assert.Equal(5, recent5.Count);
        Assert.StartsWith("Item #1", recent5[0].Content);
        Assert.Equal("Item #1 second line", recent5[0].PreviewText);
        Assert.Equal(7, await _history.GetTotalCountAsync());
    }

    [Fact]
    public async Task History_RetentionDeletesOnlyExpiredUnpinned()
    {
        var now = DateTimeOffset.UtcNow;
        var oldUnpinned = await _history.AddOrBumpAsync("Old unpinned", "notepad", "Notepad", null, 40, now.AddDays(-40));
        var oldPinned = await _history.AddOrBumpAsync("Old pinned", "notepad", "Notepad", null, 40, now.AddDays(-40));
        await _history.SetPinnedAsync(oldPinned.Id, true);
        var fresh = await _history.AddOrBumpAsync("Fresh text", "notepad", "Notepad", null, 40, now.AddDays(-2));

        var deleted = await _history.DeleteExpiredAsync(retentionDays: 30, nowUtc: now, preservePinned: true);
        Assert.Equal(1, deleted);

        Assert.Null(await _history.GetByIdAsync(oldUnpinned.Id));
        Assert.NotNull(await _history.GetByIdAsync(oldPinned.Id));
        Assert.NotNull(await _history.GetByIdAsync(fresh.Id));
    }

    [Fact]
    public async Task AppRules_SeedWhitelistDoesNotOverwriteUserBlacklist()
    {
        await _appRules.UpsertAsync("keepass", "KeePass", AppListType.Blacklist);

        var inserted = await _appRules.SeedDiscoveredAppsToWhitelistAsync(new[]
        {
            ("keepass", "KeePass 2", (string?)"C:\\keepass.exe"),
            ("notepad", "Notepad", (string?)"C:\\Windows\\notepad.exe")
        });

        Assert.Equal(1, inserted);
        var blacklist = await _appRules.GetByListTypeAsync(AppListType.Blacklist);
        var whitelist = await _appRules.GetByListTypeAsync(AppListType.Whitelist);
        Assert.Single(blacklist, r => r.ProcessName == "keepass");
        Assert.Single(whitelist, r => r.ProcessName == "notepad");
    }

    [Fact]
    public async Task Settings_RoundTripAllProperties()
    {
        var saved = new AppSettings
        {
            IsAutoCopyEnabled = false,
            SelectionDelayMs = 850,
            ListPolicyMode = AppListPolicyMode.AllowAllExceptBlacklist,
            RetentionDays = 90,
            ThemeMode = AppThemeMode.Dark,
            Language = "de-DE",
            RunAtStartup = false,
            StartMinimizedToTray = true,
            BlockPasswordFields = true,
            TerminalUiaOnly = false,
            InitialAppScanCompleted = true
        };

        await _settings.SaveAsync(saved);
        var loaded = await _settings.LoadAsync();

        Assert.Equal(saved.IsAutoCopyEnabled, loaded.IsAutoCopyEnabled);
        Assert.Equal(saved.SelectionDelayMs, loaded.SelectionDelayMs);
        Assert.Equal(saved.ListPolicyMode, loaded.ListPolicyMode);
        Assert.Equal(saved.RetentionDays, loaded.RetentionDays);
        Assert.Equal(saved.ThemeMode, loaded.ThemeMode);
        Assert.Equal(saved.Language, loaded.Language);
        Assert.Equal(saved.RunAtStartup, loaded.RunAtStartup);
        Assert.Equal(saved.TerminalUiaOnly, loaded.TerminalUiaOnly);
        Assert.Equal(saved.InitialAppScanCompleted, loaded.InitialAppScanCompleted);
    }

    [Fact]
    public void PreviewFormatter_CollapsesWhitespaceAndTruncates()
    {
        var longText = "Hello\r\n   world\tfrom   CopyApp   with a very long copied paragraph that should be truncated.";
        var preview = TextPreviewFormatter.Format(longText, 30);
        Assert.True(preview.Length <= 30);
        Assert.EndsWith("…", preview);
        Assert.DoesNotContain("\n", preview);
        Assert.DoesNotContain("  ", preview);
    }

    [Fact]
    public void DatabasePathResolver_ReadsSavedCustomPathPointer()
    {
        var bootstrapDir = Path.Combine(Path.GetTempPath(), $"copyapp_boot_{Guid.NewGuid():N}");
        var targetDir = Path.Combine(Path.GetTempPath(), $"copyapp_moved_{Guid.NewGuid():N}");
        try
        {
            var expected = Path.Combine(targetDir, DatabasePathResolver.DefaultDatabaseFileName);
            DatabasePathResolver.SaveCustomDatabasePath(expected, bootstrapDir);

            var resolved = DatabasePathResolver.Resolve(bootstrapDir);
            Assert.Equal(expected, resolved);
        }
        finally
        {
            if (Directory.Exists(bootstrapDir)) Directory.Delete(bootstrapDir, true);
            if (Directory.Exists(targetDir)) Directory.Delete(targetDir, true);
        }
    }
}

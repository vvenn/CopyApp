using System.Globalization;
using CopyApp.Core.Models;
using Microsoft.Data.Sqlite;

namespace CopyApp.Core.Data;

public sealed class SettingsRepository
{
    private readonly string _connectionString;

    public SettingsRepository(string connectionString)
    {
        _connectionString = connectionString;
    }

    public async Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT Key, Value FROM AppSettings;";
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            dict[reader.GetString(0)] = reader.GetString(1);
        }

        var settings = new AppSettings();
        if (dict.TryGetValue(nameof(AppSettings.IsAutoCopyEnabled), out var v) && bool.TryParse(v, out var b))
            settings.IsAutoCopyEnabled = b;
        if (dict.TryGetValue(nameof(AppSettings.SelectionDelayMs), out v) && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i))
            settings.SelectionDelayMs = Math.Clamp(i, 100, 5000);
        if (dict.TryGetValue(nameof(AppSettings.ListPolicyMode), out v) && Enum.TryParse<AppListPolicyMode>(v, true, out var policy))
            settings.ListPolicyMode = policy;
        if (dict.TryGetValue(nameof(AppSettings.RetentionDays), out v) && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out i))
            settings.RetentionDays = Math.Max(0, i);
        if (dict.TryGetValue(nameof(AppSettings.ThemeMode), out v) && Enum.TryParse<AppThemeMode>(v, true, out var theme))
            settings.ThemeMode = theme;
        if (dict.TryGetValue(nameof(AppSettings.Language), out v) && !string.IsNullOrWhiteSpace(v))
            settings.Language = v;
        if (dict.TryGetValue(nameof(AppSettings.RunAtStartup), out v) && bool.TryParse(v, out b))
            settings.RunAtStartup = b;
        if (dict.TryGetValue(nameof(AppSettings.StartMinimizedToTray), out v) && bool.TryParse(v, out b))
            settings.StartMinimizedToTray = b;
        if (dict.TryGetValue(nameof(AppSettings.BlockPasswordFields), out v) && bool.TryParse(v, out b))
            settings.BlockPasswordFields = b;
        if (dict.TryGetValue(nameof(AppSettings.TerminalUiaOnly), out v) && bool.TryParse(v, out b))
            settings.TerminalUiaOnly = b;
        if (dict.TryGetValue(nameof(AppSettings.TrayHistoryCount), out v) && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out i))
            settings.TrayHistoryCount = Math.Clamp(i, 1, 20);
        if (dict.TryGetValue(nameof(AppSettings.TrayPreviewLength), out v) && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out i))
            settings.TrayPreviewLength = Math.Clamp(i, 15, 120);
        if (dict.TryGetValue(nameof(AppSettings.MinCopyLength), out v) && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out i))
            settings.MinCopyLength = Math.Max(1, i);
        if (dict.TryGetValue(nameof(AppSettings.MaxCopyLength), out v) && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out i))
            settings.MaxCopyLength = Math.Max(100, i);
        if (dict.TryGetValue(nameof(AppSettings.InitialAppScanCompleted), out v) && bool.TryParse(v, out b))
            settings.InitialAppScanCompleted = b;

        return settings;
    }

    public async Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        var pairs = new (string Key, string Value)[]
        {
            (nameof(AppSettings.IsAutoCopyEnabled), settings.IsAutoCopyEnabled.ToString()),
            (nameof(AppSettings.SelectionDelayMs), settings.SelectionDelayMs.ToString(CultureInfo.InvariantCulture)),
            (nameof(AppSettings.ListPolicyMode), settings.ListPolicyMode.ToString()),
            (nameof(AppSettings.RetentionDays), settings.RetentionDays.ToString(CultureInfo.InvariantCulture)),
            (nameof(AppSettings.ThemeMode), settings.ThemeMode.ToString()),
            (nameof(AppSettings.Language), settings.Language),
            (nameof(AppSettings.RunAtStartup), settings.RunAtStartup.ToString()),
            (nameof(AppSettings.StartMinimizedToTray), settings.StartMinimizedToTray.ToString()),
            (nameof(AppSettings.BlockPasswordFields), settings.BlockPasswordFields.ToString()),
            (nameof(AppSettings.TerminalUiaOnly), settings.TerminalUiaOnly.ToString()),
            (nameof(AppSettings.TrayHistoryCount), settings.TrayHistoryCount.ToString(CultureInfo.InvariantCulture)),
            (nameof(AppSettings.TrayPreviewLength), settings.TrayPreviewLength.ToString(CultureInfo.InvariantCulture)),
            (nameof(AppSettings.MinCopyLength), settings.MinCopyLength.ToString(CultureInfo.InvariantCulture)),
            (nameof(AppSettings.MaxCopyLength), settings.MaxCopyLength.ToString(CultureInfo.InvariantCulture)),
            (nameof(AppSettings.InitialAppScanCompleted), settings.InitialAppScanCompleted.ToString())
        };

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var tx = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO AppSettings (Key, Value) VALUES ($key, $value)
            ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value;
            """;
        var pKey = cmd.Parameters.Add("$key", SqliteType.Text);
        var pVal = cmd.Parameters.Add("$value", SqliteType.Text);

        foreach (var (key, value) in pairs)
        {
            pKey.Value = key;
            pVal.Value = value;
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }

        await tx.CommitAsync(cancellationToken);
    }
}

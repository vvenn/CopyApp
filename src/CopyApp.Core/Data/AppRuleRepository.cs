using System.Globalization;
using CopyApp.Core.Models;
using CopyApp.Core.Services;
using Microsoft.Data.Sqlite;

namespace CopyApp.Core.Data;

public sealed class AppRuleRepository
{
    private readonly string _connectionString;

    public AppRuleRepository(string connectionString)
    {
        _connectionString = connectionString;
    }

    public async Task<IReadOnlyList<AppRule>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var list = new List<AppRule>();
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT Id, ProcessName, DisplayName, ExecutablePath, ListType, IsAutoDiscovered, UpdatedAtUtc
            FROM AppRules
            ORDER BY DisplayName COLLATE NOCASE ASC;
            """;

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            list.Add(Map(reader));
        }

        return list;
    }

    public async Task<IReadOnlyList<AppRule>> GetByListTypeAsync(AppListType listType, CancellationToken cancellationToken = default)
    {
        var list = new List<AppRule>();
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT Id, ProcessName, DisplayName, ExecutablePath, ListType, IsAutoDiscovered, UpdatedAtUtc
            FROM AppRules
            WHERE ListType = $listType
            ORDER BY DisplayName COLLATE NOCASE ASC;
            """;
        cmd.Parameters.AddWithValue("$listType", listType.ToString());

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            list.Add(Map(reader));
        }

        return list;
    }

    public async Task<AppRule> UpsertAsync(
        string processName,
        string displayName,
        AppListType listType,
        string? executablePath = null,
        bool isAutoDiscovered = false,
        CancellationToken cancellationToken = default)
    {
        var normalized = AppListEvaluator.NormalizeProcessName(processName);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            throw new ArgumentException("Process name cannot be empty.", nameof(processName));
        }

        var finalDisplay = string.IsNullOrWhiteSpace(displayName) ? normalized : displayName.Trim();
        var now = DateTimeOffset.UtcNow;
        var nowIso = now.ToString("O", CultureInfo.InvariantCulture);

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO AppRules (ProcessName, DisplayName, ExecutablePath, ListType, IsAutoDiscovered, UpdatedAtUtc)
            VALUES ($proc, $display, $path, $listType, $auto, $now)
            ON CONFLICT(ProcessName) DO UPDATE SET
                DisplayName = excluded.DisplayName,
                ExecutablePath = COALESCE(excluded.ExecutablePath, AppRules.ExecutablePath),
                ListType = excluded.ListType,
                IsAutoDiscovered = excluded.IsAutoDiscovered,
                UpdatedAtUtc = excluded.UpdatedAtUtc;

            SELECT Id, ProcessName, DisplayName, ExecutablePath, ListType, IsAutoDiscovered, UpdatedAtUtc
            FROM AppRules WHERE ProcessName = $proc;
            """;
        cmd.Parameters.AddWithValue("$proc", normalized);
        cmd.Parameters.AddWithValue("$display", finalDisplay);
        cmd.Parameters.AddWithValue("$path", (object?)executablePath ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$listType", listType.ToString());
        cmd.Parameters.AddWithValue("$auto", isAutoDiscovered ? 1 : 0);
        cmd.Parameters.AddWithValue("$now", nowIso);

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        return Map(reader);
    }

    /// <summary>
    /// Seeds auto-discovered installed apps into the Whitelist without overriding any existing rules
    /// (especially apps the user explicitly moved to the Blacklist).
    /// </summary>
    public async Task<int> SeedDiscoveredAppsToWhitelistAsync(
        IEnumerable<(string ProcessName, string DisplayName, string? ExecutablePath)> discoveredApps,
        CancellationToken cancellationToken = default)
    {
        var nowIso = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        var inserted = 0;

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var tx = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT OR IGNORE INTO AppRules (ProcessName, DisplayName, ExecutablePath, ListType, IsAutoDiscovered, UpdatedAtUtc)
            VALUES ($proc, $display, $path, 'Whitelist', 1, $now);
            """;

        var pProc = cmd.Parameters.Add("$proc", SqliteType.Text);
        var pDisplay = cmd.Parameters.Add("$display", SqliteType.Text);
        var pPath = cmd.Parameters.Add("$path", SqliteType.Text);
        var pNow = cmd.Parameters.Add("$now", SqliteType.Text);
        pNow.Value = nowIso;

        foreach (var app in discoveredApps)
        {
            var normalized = AppListEvaluator.NormalizeProcessName(app.ProcessName);
            if (string.IsNullOrWhiteSpace(normalized))
            {
                continue;
            }

            pProc.Value = normalized;
            pDisplay.Value = string.IsNullOrWhiteSpace(app.DisplayName) ? normalized : app.DisplayName.Trim();
            pPath.Value = (object?)app.ExecutablePath ?? DBNull.Value;
            inserted += await cmd.ExecuteNonQueryAsync(cancellationToken);
        }

        await tx.CommitAsync(cancellationToken);
        return inserted;
    }

    public async Task MoveToListAsync(long id, AppListType targetList, CancellationToken cancellationToken = default)
    {
        var nowIso = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            UPDATE AppRules
            SET ListType = $listType, IsAutoDiscovered = 0, UpdatedAtUtc = $now
            WHERE Id = $id;
            """;
        cmd.Parameters.AddWithValue("$listType", targetList.ToString());
        cmd.Parameters.AddWithValue("$now", nowIso);
        cmd.Parameters.AddWithValue("$id", id);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task DeleteAsync(long id, CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "DELETE FROM AppRules WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    private static AppRule Map(SqliteDataReader reader)
    {
        var listStr = reader.GetString(4);
        var listType = Enum.TryParse<AppListType>(listStr, true, out var parsed)
            ? parsed
            : AppListType.Whitelist;

        return new AppRule
        {
            Id = reader.GetInt64(0),
            ProcessName = reader.GetString(1),
            DisplayName = reader.GetString(2),
            ExecutablePath = reader.IsDBNull(3) ? null : reader.GetString(3),
            ListType = listType,
            IsAutoDiscovered = reader.GetInt32(5) != 0,
            UpdatedAtUtc = DateTimeOffset.Parse(reader.GetString(6), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)
        };
    }
}

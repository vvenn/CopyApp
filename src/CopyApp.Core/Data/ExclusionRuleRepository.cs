using System.Globalization;
using CopyApp.Core.Models;
using Microsoft.Data.Sqlite;

namespace CopyApp.Core.Data;

public sealed class ExclusionRuleRepository
{
    private readonly string _connectionString;

    public ExclusionRuleRepository(string connectionString)
    {
        _connectionString = connectionString;
    }

    public async Task<IReadOnlyList<ExclusionRule>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var list = new List<ExclusionRule>();
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT Id, Name, Pattern, MatchType, IsCaseSensitive, IsEnabled, CreatedAtUtc
            FROM ExclusionRules
            ORDER BY Id DESC;
            """;

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            list.Add(Map(reader));
        }

        return list;
    }

    public async Task<ExclusionRule> AddAsync(
        string name,
        string pattern,
        ExclusionMatchType matchType,
        bool isCaseSensitive = false,
        bool isEnabled = true,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(pattern))
        {
            throw new ArgumentException("Pattern cannot be empty.", nameof(pattern));
        }

        var now = DateTimeOffset.UtcNow;
        var nowIso = now.ToString("O", CultureInfo.InvariantCulture);
        var finalName = string.IsNullOrWhiteSpace(name) ? pattern : name.Trim();

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO ExclusionRules (Name, Pattern, MatchType, IsCaseSensitive, IsEnabled, CreatedAtUtc)
            VALUES ($name, $pattern, $matchType, $caseSensitive, $enabled, $created);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$name", finalName);
        cmd.Parameters.AddWithValue("$pattern", pattern);
        cmd.Parameters.AddWithValue("$matchType", matchType.ToString());
        cmd.Parameters.AddWithValue("$caseSensitive", isCaseSensitive ? 1 : 0);
        cmd.Parameters.AddWithValue("$enabled", isEnabled ? 1 : 0);
        cmd.Parameters.AddWithValue("$created", nowIso);

        var id = (long)(await cmd.ExecuteScalarAsync(cancellationToken) ?? 0L);

        return new ExclusionRule
        {
            Id = id,
            Name = finalName,
            Pattern = pattern,
            MatchType = matchType,
            IsCaseSensitive = isCaseSensitive,
            IsEnabled = isEnabled,
            CreatedAtUtc = now
        };
    }

    public async Task SetEnabledAsync(long id, bool isEnabled, CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "UPDATE ExclusionRules SET IsEnabled = $enabled WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$enabled", isEnabled ? 1 : 0);
        cmd.Parameters.AddWithValue("$id", id);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task DeleteAsync(long id, CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "DELETE FROM ExclusionRules WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    private static ExclusionRule Map(SqliteDataReader reader)
    {
        var matchStr = reader.GetString(3);
        var matchType = Enum.TryParse<ExclusionMatchType>(matchStr, true, out var parsed)
            ? parsed
            : ExclusionMatchType.Contains;

        return new ExclusionRule
        {
            Id = reader.GetInt64(0),
            Name = reader.GetString(1),
            Pattern = reader.GetString(2),
            MatchType = matchType,
            IsCaseSensitive = reader.GetInt32(4) != 0,
            IsEnabled = reader.GetInt32(5) != 0,
            CreatedAtUtc = DateTimeOffset.Parse(reader.GetString(6), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)
        };
    }
}

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using CopyApp.Core.Models;
using CopyApp.Core.Services;
using Microsoft.Data.Sqlite;

namespace CopyApp.Core.Data;

public sealed class HistoryRepository
{
    private readonly string _connectionString;

    public HistoryRepository(string connectionString)
    {
        _connectionString = connectionString;
    }

    public async Task<ClipboardItem> AddOrBumpAsync(
        string content,
        string? sourceProcessName,
        string? sourceAppDisplayName,
        string? sourceWindowTitle,
        int previewLength = 40,
        DateTimeOffset? timestampUtc = null,
        CancellationToken cancellationToken = default)
    {
        var now = (timestampUtc ?? DateTimeOffset.UtcNow).ToUniversalTime();
        var nowIso = now.ToString("O", CultureInfo.InvariantCulture);
        var hash = ComputeSha256(content);
        var preview = TextPreviewFormatter.Format(content, previewLength);

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var findCmd = connection.CreateCommand();
        findCmd.CommandText = """
            SELECT Id, Content, PreviewText, ContentHash, SourceProcessName, SourceAppDisplayName,
                   SourceWindowTitle, CreatedAtUtc, LastUsedAtUtc, IsPinned
            FROM ClipboardHistory
            WHERE ContentHash = $hash AND Content = $content
            LIMIT 1;
            """;
        findCmd.Parameters.AddWithValue("$hash", hash);
        findCmd.Parameters.AddWithValue("$content", content);

        ClipboardItem? existing = null;
        await using (var reader = await findCmd.ExecuteReaderAsync(cancellationToken))
        {
            if (await reader.ReadAsync(cancellationToken))
            {
                existing = Map(reader);
            }
        }

        if (existing is not null)
        {
            await using var updateCmd = connection.CreateCommand();
            updateCmd.CommandText = """
                UPDATE ClipboardHistory
                SET LastUsedAtUtc = $now,
                    PreviewText = $preview,
                    SourceProcessName = COALESCE($proc, SourceProcessName),
                    SourceAppDisplayName = COALESCE($app, SourceAppDisplayName),
                    SourceWindowTitle = COALESCE($title, SourceWindowTitle)
                WHERE Id = $id;
                """;
            updateCmd.Parameters.AddWithValue("$now", nowIso);
            updateCmd.Parameters.AddWithValue("$preview", preview);
            updateCmd.Parameters.AddWithValue("$proc", (object?)sourceProcessName ?? DBNull.Value);
            updateCmd.Parameters.AddWithValue("$app", (object?)sourceAppDisplayName ?? DBNull.Value);
            updateCmd.Parameters.AddWithValue("$title", (object?)sourceWindowTitle ?? DBNull.Value);
            updateCmd.Parameters.AddWithValue("$id", existing.Id);
            await updateCmd.ExecuteNonQueryAsync(cancellationToken);

            existing.LastUsedAtUtc = now;
            existing.PreviewText = preview;
            existing.SourceProcessName ??= sourceProcessName;
            existing.SourceAppDisplayName ??= sourceAppDisplayName;
            existing.SourceWindowTitle ??= sourceWindowTitle;
            return existing;
        }

        await using var insertCmd = connection.CreateCommand();
        insertCmd.CommandText = """
            INSERT INTO ClipboardHistory
                (Content, PreviewText, ContentHash, SourceProcessName, SourceAppDisplayName, SourceWindowTitle, CreatedAtUtc, LastUsedAtUtc, IsPinned)
            VALUES
                ($content, $preview, $hash, $proc, $app, $title, $created, $lastUsed, 0);
            SELECT last_insert_rowid();
            """;
        insertCmd.Parameters.AddWithValue("$content", content);
        insertCmd.Parameters.AddWithValue("$preview", preview);
        insertCmd.Parameters.AddWithValue("$hash", hash);
        insertCmd.Parameters.AddWithValue("$proc", (object?)sourceProcessName ?? DBNull.Value);
        insertCmd.Parameters.AddWithValue("$app", (object?)sourceAppDisplayName ?? DBNull.Value);
        insertCmd.Parameters.AddWithValue("$title", (object?)sourceWindowTitle ?? DBNull.Value);
        insertCmd.Parameters.AddWithValue("$created", nowIso);
        insertCmd.Parameters.AddWithValue("$lastUsed", nowIso);

        var id = (long)(await insertCmd.ExecuteScalarAsync(cancellationToken) ?? 0L);

        return new ClipboardItem
        {
            Id = id,
            Content = content,
            PreviewText = preview,
            ContentHash = hash,
            SourceProcessName = sourceProcessName,
            SourceAppDisplayName = sourceAppDisplayName,
            SourceWindowTitle = sourceWindowTitle,
            CreatedAtUtc = now,
            LastUsedAtUtc = now,
            IsPinned = false
        };
    }

    public async Task<IReadOnlyList<ClipboardItem>> GetRecentAsync(
        int limit = 5,
        bool pinnedFirst = false,
        CancellationToken cancellationToken = default)
    {
        var results = new List<ClipboardItem>();
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = pinnedFirst
            ? """
              SELECT Id, Content, PreviewText, ContentHash, SourceProcessName, SourceAppDisplayName,
                     SourceWindowTitle, CreatedAtUtc, LastUsedAtUtc, IsPinned
              FROM ClipboardHistory
              ORDER BY IsPinned DESC, LastUsedAtUtc DESC, Id DESC
              LIMIT $limit;
              """
            : """
              SELECT Id, Content, PreviewText, ContentHash, SourceProcessName, SourceAppDisplayName,
                     SourceWindowTitle, CreatedAtUtc, LastUsedAtUtc, IsPinned
              FROM ClipboardHistory
              ORDER BY LastUsedAtUtc DESC, Id DESC
              LIMIT $limit;
              """;
        cmd.Parameters.AddWithValue("$limit", Math.Max(1, limit));

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            results.Add(Map(reader));
        }

        return results;
    }

    public async Task<IReadOnlyList<ClipboardItem>> SearchAsync(
        string? query,
        int limit = 200,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return await GetRecentAsync(limit, pinnedFirst: true, cancellationToken);
        }

        var trimmed = query.Trim();
        var results = new List<ClipboardItem>();
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        // Use LIKE for exact substring reliability across Unicode (Latin, German umlauts, Cyrillic) and punctuation.
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT Id, Content, PreviewText, ContentHash, SourceProcessName, SourceAppDisplayName,
                   SourceWindowTitle, CreatedAtUtc, LastUsedAtUtc, IsPinned
            FROM ClipboardHistory
            WHERE Content LIKE $like ESCAPE '\'
               OR COALESCE(SourceAppDisplayName, '') LIKE $like ESCAPE '\'
               OR COALESCE(SourceProcessName, '') LIKE $like ESCAPE '\'
               OR COALESCE(SourceWindowTitle, '') LIKE $like ESCAPE '\'
            ORDER BY IsPinned DESC, LastUsedAtUtc DESC, Id DESC
            LIMIT $limit;
            """;
        var escaped = trimmed.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
        cmd.Parameters.AddWithValue("$like", $"%{escaped}%");
        cmd.Parameters.AddWithValue("$limit", Math.Max(1, limit));

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            results.Add(Map(reader));
        }

        return results;
    }

    public async Task<ClipboardItem?> GetByIdAsync(long id, CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT Id, Content, PreviewText, ContentHash, SourceProcessName, SourceAppDisplayName,
                   SourceWindowTitle, CreatedAtUtc, LastUsedAtUtc, IsPinned
            FROM ClipboardHistory
            WHERE Id = $id;
            """;
        cmd.Parameters.AddWithValue("$id", id);

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? Map(reader) : null;
    }

    public async Task SetPinnedAsync(long id, bool isPinned, CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "UPDATE ClipboardHistory SET IsPinned = $pinned WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$pinned", isPinned ? 1 : 0);
        cmd.Parameters.AddWithValue("$id", id);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task TouchLastUsedAsync(long id, DateTimeOffset? timestampUtc = null, CancellationToken cancellationToken = default)
    {
        var nowIso = (timestampUtc ?? DateTimeOffset.UtcNow).ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "UPDATE ClipboardHistory SET LastUsedAtUtc = $now WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$now", nowIso);
        cmd.Parameters.AddWithValue("$id", id);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task DeleteAsync(long id, CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "DELETE FROM ClipboardHistory WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<int> ClearAllAsync(bool keepPinned = false, CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = keepPinned
            ? "DELETE FROM ClipboardHistory WHERE IsPinned = 0;"
            : "DELETE FROM ClipboardHistory;";
        var deleted = await cmd.ExecuteNonQueryAsync(cancellationToken);

        await using var vacuum = connection.CreateCommand();
        vacuum.CommandText = "PRAGMA incremental_vacuum;";
        await vacuum.ExecuteNonQueryAsync(cancellationToken);

        return deleted;
    }

    public async Task<int> DeleteExpiredAsync(
        int retentionDays,
        DateTimeOffset? nowUtc = null,
        bool preservePinned = true,
        CancellationToken cancellationToken = default)
    {
        if (retentionDays <= 0)
        {
            return 0;
        }

        var cutoff = (nowUtc ?? DateTimeOffset.UtcNow).ToUniversalTime().AddDays(-retentionDays);
        var cutoffIso = cutoff.ToString("O", CultureInfo.InvariantCulture);

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = preservePinned
            ? "DELETE FROM ClipboardHistory WHERE IsPinned = 0 AND LastUsedAtUtc < $cutoff;"
            : "DELETE FROM ClipboardHistory WHERE LastUsedAtUtc < $cutoff;";
        cmd.Parameters.AddWithValue("$cutoff", cutoffIso);

        var deleted = await cmd.ExecuteNonQueryAsync(cancellationToken);
        if (deleted > 0)
        {
            await using var vacuum = connection.CreateCommand();
            vacuum.CommandText = "PRAGMA incremental_vacuum;";
            await vacuum.ExecuteNonQueryAsync(cancellationToken);
        }

        return deleted;
    }

    public async Task<long> GetTotalCountAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM ClipboardHistory;";
        return (long)(await cmd.ExecuteScalarAsync(cancellationToken) ?? 0L);
    }

    private static ClipboardItem Map(SqliteDataReader reader)
    {
        return new ClipboardItem
        {
            Id = reader.GetInt64(0),
            Content = reader.GetString(1),
            PreviewText = reader.GetString(2),
            ContentHash = reader.GetString(3),
            SourceProcessName = reader.IsDBNull(4) ? null : reader.GetString(4),
            SourceAppDisplayName = reader.IsDBNull(5) ? null : reader.GetString(5),
            SourceWindowTitle = reader.IsDBNull(6) ? null : reader.GetString(6),
            CreatedAtUtc = DateTimeOffset.Parse(reader.GetString(7), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
            LastUsedAtUtc = DateTimeOffset.Parse(reader.GetString(8), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
            IsPinned = reader.GetInt32(9) != 0
        };
    }

    public static string ComputeSha256(string text)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexString(bytes);
    }
}

using Microsoft.Data.Sqlite;

namespace CopyApp.Core.Data;

public sealed class SqliteDatabaseInitializer
{
    private readonly string _connectionString;

    public SqliteDatabaseInitializer(string connectionString)
    {
        _connectionString = connectionString;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            PRAGMA journal_mode = WAL;
            PRAGMA synchronous = NORMAL;
            PRAGMA foreign_keys = ON;
            PRAGMA auto_vacuum = INCREMENTAL;

            CREATE TABLE IF NOT EXISTS ClipboardHistory (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Content TEXT NOT NULL,
                PreviewText TEXT NOT NULL,
                ContentHash TEXT NOT NULL,
                SourceProcessName TEXT,
                SourceAppDisplayName TEXT,
                SourceWindowTitle TEXT,
                CreatedAtUtc TEXT NOT NULL,
                LastUsedAtUtc TEXT NOT NULL,
                IsPinned INTEGER NOT NULL DEFAULT 0
            );

            CREATE INDEX IF NOT EXISTS IX_ClipboardHistory_LastUsed
                ON ClipboardHistory(LastUsedAtUtc DESC);
            CREATE INDEX IF NOT EXISTS IX_ClipboardHistory_Hash
                ON ClipboardHistory(ContentHash);
            CREATE INDEX IF NOT EXISTS IX_ClipboardHistory_Created
                ON ClipboardHistory(CreatedAtUtc DESC);

            CREATE VIRTUAL TABLE IF NOT EXISTS ClipboardHistoryFts USING fts5(
                Content,
                SourceAppDisplayName,
                SourceWindowTitle,
                content='ClipboardHistory',
                content_rowid='Id'
            );

            CREATE TRIGGER IF NOT EXISTS ClipboardHistory_ai AFTER INSERT ON ClipboardHistory BEGIN
                INSERT INTO ClipboardHistoryFts(rowid, Content, SourceAppDisplayName, SourceWindowTitle)
                VALUES (new.Id, new.Content, COALESCE(new.SourceAppDisplayName, ''), COALESCE(new.SourceWindowTitle, ''));
            END;

            CREATE TRIGGER IF NOT EXISTS ClipboardHistory_ad AFTER DELETE ON ClipboardHistory BEGIN
                INSERT INTO ClipboardHistoryFts(ClipboardHistoryFts, rowid, Content, SourceAppDisplayName, SourceWindowTitle)
                VALUES ('delete', old.Id, old.Content, COALESCE(old.SourceAppDisplayName, ''), COALESCE(old.SourceWindowTitle, ''));
            END;

            CREATE TRIGGER IF NOT EXISTS ClipboardHistory_au AFTER UPDATE ON ClipboardHistory BEGIN
                INSERT INTO ClipboardHistoryFts(ClipboardHistoryFts, rowid, Content, SourceAppDisplayName, SourceWindowTitle)
                VALUES ('delete', old.Id, old.Content, COALESCE(old.SourceAppDisplayName, ''), COALESCE(old.SourceWindowTitle, ''));
                INSERT INTO ClipboardHistoryFts(rowid, Content, SourceAppDisplayName, SourceWindowTitle)
                VALUES (new.Id, new.Content, COALESCE(new.SourceAppDisplayName, ''), COALESCE(new.SourceWindowTitle, ''));
            END;

            CREATE TABLE IF NOT EXISTS AppRules (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                ProcessName TEXT NOT NULL UNIQUE COLLATE NOCASE,
                DisplayName TEXT NOT NULL,
                ExecutablePath TEXT,
                ListType TEXT NOT NULL CHECK(ListType IN ('Whitelist', 'Blacklist')),
                IsAutoDiscovered INTEGER NOT NULL DEFAULT 0,
                UpdatedAtUtc TEXT NOT NULL
            );

            CREATE INDEX IF NOT EXISTS IX_AppRules_ListType
                ON AppRules(ListType, DisplayName);

            CREATE TABLE IF NOT EXISTS ExclusionRules (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Name TEXT NOT NULL,
                Pattern TEXT NOT NULL,
                MatchType TEXT NOT NULL CHECK(MatchType IN ('Contains', 'Exact', 'Regex')),
                IsCaseSensitive INTEGER NOT NULL DEFAULT 0,
                IsEnabled INTEGER NOT NULL DEFAULT 1,
                CreatedAtUtc TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS AppSettings (
                Key TEXT PRIMARY KEY,
                Value TEXT NOT NULL
            );
            """;

        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }
}

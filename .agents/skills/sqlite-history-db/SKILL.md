---
name: sqlite-history-db
description: >-
  Use when inspecting, migrating, or querying CopyApp's SQLite clipboard history
  database, configuring retention cleanup, or operating the project's SQLite MCP server.
---

# CopyApp SQLite History Database & MCP

## Database Location

1. Override via environment variable: `COPYAPP_DB_PATH`
2. Packaged MSIX runtime: `%LOCALAPPDATA%\Packages\CopyApp.Desktop_*\LocalState\copyapp.db`
3. Unpackaged development runtime: `%LOCALAPPDATA%\CopyApp\copyapp.db`

## Tables

- `ClipboardHistory` (+ external-content FTS5 table `ClipboardHistoryFts` kept in sync by `AFTER INSERT/UPDATE/DELETE` triggers)
- `AppRules` (`Whitelist` / `Blacklist`, unique case-insensitive `ProcessName`)
- `ExclusionRules` (`Contains` / `Exact` / `Regex`, strict block list)
- `AppSettings` (key-value store for delay, retention days, theme, language, list policy, startup)

## Using the Project DB MCP Server

The local SQLite MCP server lives in `tools/copyapp-db-mcp/` and is registered in `.agents/plugins/copyapp-db-mcp/mcp_config.json` and `.mcp.json`.

- Inspect DB metadata: `get_db_info`, `list_tables`, `describe_table`
- Read-only SQL: `query_readonly` (enforces `PRAGMA query_only = ON`)
- History inspection: `get_recent_history`, `search_history`, `cleanup_expired_history`
- Rule management: `list_app_rules`, `set_app_rule`, `list_exclusion_rules`, `add_exclusion_rule`

## Schema Change Checklist

1. Update `src/CopyApp.Core/Data/SqliteDatabaseInitializer.cs` with idempotent DDL (`CREATE ... IF NOT EXISTS`).
2. Update corresponding repository methods in `src/CopyApp.Core/Data/`.
3. Update `tools/copyapp-db-mcp/server.py` if new tables/columns need MCP exposure.
4. Run both `dotnet test tests/CopyApp.Tests/CopyApp.Tests.csproj` and `uv run --directory tools/copyapp-db-mcp pytest`.

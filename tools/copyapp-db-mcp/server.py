from __future__ import annotations

import glob
import hashlib
import os
import re
import sqlite3
from datetime import datetime, timedelta, timezone
from pathlib import Path
from typing import Any

try:
    from mcp.server.mcpserver import MCPServer
    mcp = MCPServer("copyapp-db")
except ImportError:
    from mcp.server.fastmcp import FastMCP
    mcp = FastMCP("copyapp-db")

SCHEMA_SQL = """
PRAGMA journal_mode = WAL;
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

CREATE TABLE IF NOT EXISTS AppRules (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    ProcessName TEXT NOT NULL UNIQUE COLLATE NOCASE,
    DisplayName TEXT NOT NULL,
    ExecutablePath TEXT,
    ListType TEXT NOT NULL CHECK(ListType IN ('Whitelist', 'Blacklist')),
    IsAutoDiscovered INTEGER NOT NULL DEFAULT 0,
    UpdatedAtUtc TEXT NOT NULL
);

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
"""


def resolve_db_path(override_path: str | None = None) -> Path:
    """Resolve the active CopyApp SQLite database path."""
    if override_path:
        return Path(override_path)

    env_path = os.environ.get("COPYAPP_DB_PATH")
    if env_path:
        return Path(env_path)

    local_app_data = os.environ.get("LOCALAPPDATA")
    if local_app_data:
        # Check custom database pointer files first (when user moved copyapp.db to another folder).
        msix_pointer_pattern = os.path.join(
            local_app_data, "Packages", "CopyApp.Desktop_*", "LocalState", "db_path.txt"
        )
        pointer_candidates = sorted(
            glob.glob(msix_pointer_pattern), key=os.path.getmtime, reverse=True
        )
        pointer_candidates.append(os.path.join(local_app_data, "CopyApp", "db_path.txt"))
        for ptr_file in pointer_candidates:
            if os.path.isfile(ptr_file):
                try:
                    custom = Path(ptr_file).read_text(encoding="utf-8").strip()
                    if custom:
                        return Path(custom)
                except OSError:
                    pass

        msix_pattern = os.path.join(
            local_app_data, "Packages", "CopyApp.Desktop_*", "LocalState", "copyapp.db"
        )
        matches = sorted(glob.glob(msix_pattern), key=os.path.getmtime, reverse=True)
        if matches:
            return Path(matches[0])

        return Path(local_app_data) / "CopyApp" / "copyapp.db"

    return Path.cwd() / "copyapp.db"


def _connect(readonly: bool = False, db_path: Path | None = None) -> sqlite3.Connection:
    path = db_path or resolve_db_path()
    if readonly:
        if not path.exists():
            raise FileNotFoundError(f"Database file not found at {path}")
        uri = f"{path.resolve().as_uri()}?mode=ro"
        conn = sqlite3.connect(uri, uri=True, timeout=5.0)
        conn.execute("PRAGMA query_only = ON;")
    else:
        path.parent.mkdir(parents=True, exist_ok=True)
        conn = sqlite3.connect(str(path), timeout=5.0)
        conn.executescript(SCHEMA_SQL)
    conn.row_factory = sqlite3.Row
    return conn


def _normalize_process_name(name: str) -> str:
    cleaned = os.path.basename(name.strip().strip('"'))
    if cleaned.lower().endswith(".exe"):
        cleaned = cleaned[:-4]
    return cleaned.strip().lower()


def _format_preview(text: str, max_length: int = 40) -> str:
    collapsed = " ".join(text.strip().split())
    if len(collapsed) <= max_length:
        return collapsed
    return collapsed[: max(4, max_length - 1)].rstrip() + "…"


@mcp.tool()
def get_db_info() -> dict[str, Any]:
    """Return the resolved SQLite database path, file size, table row counts, and current settings."""
    path = resolve_db_path()
    exists = path.exists()
    info: dict[str, Any] = {
        "database_path": str(path),
        "exists": exists,
        "size_bytes": path.stat().st_size if exists else 0,
        "counts": {},
        "settings": {},
    }
    if not exists:
        return info

    with _connect(readonly=True, db_path=path) as conn:
        for table in ("ClipboardHistory", "AppRules", "ExclusionRules", "AppSettings"):
            row = conn.execute(
                "SELECT name FROM sqlite_master WHERE type='table' AND name=?", (table,)
            ).fetchone()
            if row:
                info["counts"][table] = conn.execute(f"SELECT COUNT(*) FROM {table}").fetchone()[0]

        if "AppSettings" in info["counts"]:
            for r in conn.execute("SELECT Key, Value FROM AppSettings ORDER BY Key"):
                info["settings"][r["Key"]] = r["Value"]

    return info


@mcp.tool()
def list_tables() -> list[dict[str, Any]]:
    """List all tables and virtual tables in the CopyApp SQLite database."""
    with _connect(readonly=True) as conn:
        rows = conn.execute(
            "SELECT name, type FROM sqlite_master WHERE type IN ('table', 'view') ORDER BY name"
        ).fetchall()
        return [dict(r) for r in rows]


@mcp.tool()
def describe_table(table_name: str) -> list[dict[str, Any]]:
    """Describe columns of a table in the CopyApp SQLite database."""
    if not re.fullmatch(r"[A-Za-z_][A-Za-z0-9_]*", table_name):
        raise ValueError("Invalid table name.")
    with _connect(readonly=True) as conn:
        rows = conn.execute(f"PRAGMA table_info({table_name})").fetchall()
        return [dict(r) for r in rows]


@mcp.tool()
def query_readonly(sql: str, max_rows: int = 100) -> dict[str, Any]:
    """Execute a safe read-only SELECT/WITH/EXPLAIN SQL query against the CopyApp SQLite database."""
    stripped = sql.strip().lstrip("(")
    upper = stripped.upper()
    if not (upper.startswith("SELECT") or upper.startswith("WITH") or upper.startswith("EXPLAIN") or upper.startswith("PRAGMA")):
        raise ValueError("Only read-only SELECT, WITH, EXPLAIN, or PRAGMA statements are allowed.")

    limit = max(1, min(max_rows, 500))
    with _connect(readonly=True) as conn:
        cur = conn.execute(sql)
        rows = cur.fetchmany(limit)
        columns = [desc[0] for desc in (cur.description or [])]
        return {
            "columns": columns,
            "row_count": len(rows),
            "rows": [dict(r) for r in rows],
        }


@mcp.tool()
def get_recent_history(limit: int = 5, preview_length: int = 40) -> list[dict[str, Any]]:
    """Return the most recent clipboard history entries (default 5, matching the tray context menu)."""
    n = max(1, min(limit, 100))
    with _connect(readonly=True) as conn:
        rows = conn.execute(
            """
            SELECT Id, Content, PreviewText, SourceProcessName, SourceAppDisplayName,
                   SourceWindowTitle, CreatedAtUtc, LastUsedAtUtc, IsPinned
            FROM ClipboardHistory
            ORDER BY LastUsedAtUtc DESC, Id DESC
            LIMIT ?
            """,
            (n,),
        ).fetchall()
        result = []
        for r in rows:
            item = dict(r)
            item["ShortPreview"] = _format_preview(item["Content"], preview_length)
            result.append(item)
        return result


@mcp.tool()
def search_history(query: str = "", process_name: str | None = None, limit: int = 50) -> list[dict[str, Any]]:
    """Search clipboard history by text substring and/or source process name."""
    n = max(1, min(limit, 200))
    sql = """
        SELECT Id, Content, PreviewText, SourceProcessName, SourceAppDisplayName,
               SourceWindowTitle, CreatedAtUtc, LastUsedAtUtc, IsPinned
        FROM ClipboardHistory
        WHERE 1 = 1
    """
    params: list[Any] = []
    if query.strip():
        escaped = query.strip().replace("\\", "\\\\").replace("%", "\\%").replace("_", "\\_")
        sql += " AND (Content LIKE ? ESCAPE '\\' OR COALESCE(SourceAppDisplayName, '') LIKE ? ESCAPE '\\')"
        like_val = f"%{escaped}%"
        params.extend([like_val, like_val])

    if process_name and process_name.strip():
        sql += " AND LOWER(COALESCE(SourceProcessName, '')) = ?"
        params.append(_normalize_process_name(process_name))

    sql += " ORDER BY IsPinned DESC, LastUsedAtUtc DESC, Id DESC LIMIT ?"
    params.append(n)

    with _connect(readonly=True) as conn:
        rows = conn.execute(sql, params).fetchall()
        return [dict(r) for r in rows]


@mcp.tool()
def list_app_rules(list_type: str | None = None) -> list[dict[str, Any]]:
    """List applications in the Whitelist and/or Blacklist."""
    with _connect(readonly=True) as conn:
        if list_type in ("Whitelist", "Blacklist"):
            rows = conn.execute(
                "SELECT * FROM AppRules WHERE ListType = ? ORDER BY DisplayName COLLATE NOCASE",
                (list_type,),
            ).fetchall()
        else:
            rows = conn.execute(
                "SELECT * FROM AppRules ORDER BY ListType, DisplayName COLLATE NOCASE"
            ).fetchall()
        return [dict(r) for r in rows]


@mcp.tool()
def set_app_rule(
    process_name: str,
    list_type: str,
    display_name: str | None = None,
    executable_path: str | None = None,
) -> dict[str, Any]:
    """Add or move an application between Whitelist and Blacklist."""
    if list_type not in ("Whitelist", "Blacklist"):
        raise ValueError("list_type must be 'Whitelist' or 'Blacklist'.")

    normalized = _normalize_process_name(process_name)
    if not normalized:
        raise ValueError("process_name cannot be empty.")

    final_display = (display_name or normalized).strip()
    now_iso = datetime.now(timezone.utc).isoformat()

    with _connect(readonly=False) as conn:
        conn.execute(
            """
            INSERT INTO AppRules (ProcessName, DisplayName, ExecutablePath, ListType, IsAutoDiscovered, UpdatedAtUtc)
            VALUES (?, ?, ?, ?, 0, ?)
            ON CONFLICT(ProcessName) DO UPDATE SET
                DisplayName = excluded.DisplayName,
                ExecutablePath = COALESCE(excluded.ExecutablePath, AppRules.ExecutablePath),
                ListType = excluded.ListType,
                IsAutoDiscovered = 0,
                UpdatedAtUtc = excluded.UpdatedAtUtc
            """,
            (normalized, final_display, executable_path, list_type, now_iso),
        )
        conn.commit()
        row = conn.execute("SELECT * FROM AppRules WHERE ProcessName = ?", (normalized,)).fetchone()
        return dict(row)


@mcp.tool()
def list_exclusion_rules() -> list[dict[str, Any]]:
    """List all text/regex exclusion rules."""
    with _connect(readonly=True) as conn:
        rows = conn.execute("SELECT * FROM ExclusionRules ORDER BY Id DESC").fetchall()
        return [dict(r) for r in rows]


@mcp.tool()
def add_exclusion_rule(
    name: str,
    pattern: str,
    match_type: str = "Contains",
    is_case_sensitive: bool = False,
) -> dict[str, Any]:
    """Add a strict text or regex exclusion rule ('never copy')."""
    if match_type not in ("Contains", "Exact", "Regex"):
        raise ValueError("match_type must be 'Contains', 'Exact', or 'Regex'.")
    if not pattern:
        raise ValueError("pattern cannot be empty.")
    if match_type == "Regex":
        re.compile(pattern)

    now_iso = datetime.now(timezone.utc).isoformat()
    final_name = name.strip() or pattern

    with _connect(readonly=False) as conn:
        cur = conn.execute(
            """
            INSERT INTO ExclusionRules (Name, Pattern, MatchType, IsCaseSensitive, IsEnabled, CreatedAtUtc)
            VALUES (?, ?, ?, ?, 1, ?)
            """,
            (final_name, pattern, match_type, 1 if is_case_sensitive else 0, now_iso),
        )
        conn.commit()
        row = conn.execute("SELECT * FROM ExclusionRules WHERE Id = ?", (cur.lastrowid,)).fetchone()
        return dict(row)


@mcp.tool()
def cleanup_expired_history(retention_days: int | None = None, dry_run: bool = True) -> dict[str, Any]:
    """Preview (dry_run=True) or delete expired unpinned history items older than retention_days."""
    with _connect(readonly=dry_run) as conn:
        days = retention_days
        if days is None:
            row = conn.execute("SELECT Value FROM AppSettings WHERE Key = 'RetentionDays'").fetchone()
            days = int(row["Value"]) if row else 30

        if days <= 0:
            return {"retention_days": days, "dry_run": dry_run, "affected_count": 0}

        cutoff_iso = (datetime.now(timezone.utc) - timedelta(days=days)).isoformat()
        count = conn.execute(
            "SELECT COUNT(*) FROM ClipboardHistory WHERE IsPinned = 0 AND LastUsedAtUtc < ?",
            (cutoff_iso,),
        ).fetchone()[0]

        if not dry_run and count > 0:
            conn.execute(
                "DELETE FROM ClipboardHistory WHERE IsPinned = 0 AND LastUsedAtUtc < ?",
                (cutoff_iso,),
            )
            conn.commit()
            conn.execute("PRAGMA incremental_vacuum;")

        return {
            "retention_days": days,
            "cutoff_utc": cutoff_iso,
            "dry_run": dry_run,
            "affected_count": count,
        }


if __name__ == "__main__":
    mcp.run()

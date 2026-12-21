from __future__ import annotations

import hashlib
from datetime import datetime, timedelta, timezone
from pathlib import Path

import pytest

import server


@pytest.fixture()
def temp_db(tmp_path: Path, monkeypatch: pytest.MonkeyPatch) -> Path:
    db_path = tmp_path / "copyapp_test.db"
    monkeypatch.setenv("COPYAPP_DB_PATH", str(db_path))

    with server._connect(readonly=False, db_path=db_path) as conn:
        now = datetime.now(timezone.utc)
        for i in range(1, 7):
            content = f"Sample copied item {i} with some extra text for preview truncation test"
            ts = (now - timedelta(days=(6 - i) * 10)).isoformat()
            conn.execute(
                """
                INSERT INTO ClipboardHistory
                    (Content, PreviewText, ContentHash, SourceProcessName, SourceAppDisplayName,
                     SourceWindowTitle, CreatedAtUtc, LastUsedAtUtc, IsPinned)
                VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?)
                """,
                (
                    content,
                    server._format_preview(content, 40),
                    hashlib.sha256(content.encode()).hexdigest(),
                    "notepad",
                    "Notepad",
                    "Notes.txt",
                    ts,
                    ts,
                    1 if i == 1 else 0,
                ),
            )
        conn.execute(
            "INSERT INTO AppSettings (Key, Value) VALUES ('RetentionDays', '25')"
        )
        conn.commit()
    return db_path


def test_db_info_and_schema(temp_db: Path) -> None:
    info = server.get_db_info()
    assert info["exists"] is True
    assert info["counts"]["ClipboardHistory"] == 6
    assert info["settings"]["RetentionDays"] == "25"

    tables = [t["name"] for t in server.list_tables()]
    assert "ClipboardHistory" in tables
    assert "AppRules" in tables
    assert "ExclusionRules" in tables

    cols = [c["name"] for c in server.describe_table("ClipboardHistory")]
    assert "Content" in cols


def test_recent_5_and_search(temp_db: Path) -> None:
    recent = server.get_recent_history(limit=5, preview_length=25)
    assert len(recent) == 5
    assert "Sample copied item 6" in recent[0]["Content"]
    assert len(recent[0]["ShortPreview"]) <= 25
    assert recent[0]["ShortPreview"].endswith("…")

    found = server.search_history(query="item 4", process_name="notepad.exe")
    assert len(found) == 1
    assert "item 4" in found[0]["Content"]


def test_query_readonly_blocks_mutations(temp_db: Path) -> None:
    res = server.query_readonly("SELECT COUNT(*) AS cnt FROM ClipboardHistory")
    assert res["rows"][0]["cnt"] == 6

    with pytest.raises(ValueError):
        server.query_readonly("DELETE FROM ClipboardHistory")


def test_app_rules_and_exclusions(temp_db: Path) -> None:
    added = server.set_app_rule("KeePass.exe", "Blacklist", "KeePass 2")
    assert added["ProcessName"] == "keepass"
    assert added["ListType"] == "Blacklist"

    blacklisted = server.list_app_rules("Blacklist")
    assert len(blacklisted) == 1

    excl = server.add_exclusion_rule("API Key", r"sk-[A-Za-z0-9]+", "Regex")
    assert excl["MatchType"] == "Regex"
    assert len(server.list_exclusion_rules()) == 1


def test_retention_cleanup_dry_run_and_execute(temp_db: Path) -> None:
    dry = server.cleanup_expired_history(retention_days=25, dry_run=True)
    # Items 2 and 3 are 40 and 30 days old (item 1 is pinned so preserved)
    assert dry["affected_count"] == 2

    real = server.cleanup_expired_history(retention_days=25, dry_run=False)
    assert real["affected_count"] == 2

    after = server.query_readonly("SELECT COUNT(*) AS cnt FROM ClipboardHistory")
    assert after["rows"][0]["cnt"] == 4

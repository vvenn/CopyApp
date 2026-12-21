# CopyApp (Windows App SDK 1.8 + WinUI 3 + MSIX)

A minimalist native Windows utility that automatically copies selected text after a configurable delay, backed by a fast SQLite history database, strict exclusion rules, Whitelist/Blacklist app management, silent system tray autostart, a one-click MSIX GUI installer, 3-language live localization (**English**, **German**, and **Russian**), and **Auto / Light / Dark** Fluent 2 themes.

---

## Features

1. **Automatic Copy on Text Selection**:
   - Global low-level hooks (`WH_MOUSE_LL`, `WH_KEYBOARD_LL`) detect mouse drag, double/triple-click, and keyboard selections (`Shift` + navigation, `Ctrl+A`).
   - Configurable selection delay (`150–3000 ms`, default `500 ms`).
   - Hybrid capture pipeline: tries Windows UI Automation (`TextPattern.GetSelection()`) first, with a safe `Ctrl+C` fallback when needed.
   - Built-in terminal safety (`WindowsTerminal`, `cmd`, `powershell`, `pwsh`, etc.) uses UI Automation only so `Ctrl+C` never interrupts running shell commands.
2. **Strict Exclusions ("No Exceptions")**:
   - Automatically blocks Windows password input fields via UI Automation (`UIA.IsPassword`).
   - User-defined exclusion rules: **Exact match**, **Contains**, and **Regular expression (Regex)** with optional case sensitivity and live regex validation.
   - If fallback capture hits an exclusion rule, the previous clipboard content is immediately restored and nothing is saved to SQLite.
3. **Whitelist & Blacklist App Management**:
   - Automatically scans installed Windows applications on first launch (Uninstall registry keys, Start Menu shortcuts, MSIX/Store packages, and running GUI processes) and populates the **Whitelist**.
   - **Blacklist** always takes top priority over Whitelist.
   - Switchable policy for unknown apps: **Whitelist only** (default) or **Allow all apps except Blacklist**.
4. **Silent Autostart, System Tray & Single Instance**:
   - Native Windows startup registration via MSIX `StartupTask` (`CopyAppStartupTask`).
   - Starts minimized directly into the system tray without flashing or showing the main window.
   - Single-instance enforcement (`AppInstance`): launching the app while it is already running brings up the existing window from the tray.
   - Closing the window (`×`) minimizes to the system tray; full quit is available from both the sidebar **Exit** item and the system tray context menu.
5. **SQLite History, Database Relocation & Tray Quick-Pick**:
   - SQLite in `WAL` mode with `FTS5` search, deduplication, and item pinning.
   - The system tray context menu always shows the **last 5 copied items** as compact single-line previews (clicking any entry copies the full text back to the clipboard).
   - Configurable history retention (`1`, `7`, `30`, `90`, `365` days, or keep forever) plus manual expired-item cleanup.
   - **Move...** button safely relocates `copyapp.db` to any user-chosen folder (`PRAGMA wal_checkpoint(TRUNCATE)`) and persists the new location permanently in `db_path.txt`.
6. **3 Languages, Adaptive Themes & Built-In Reference**:
   - Instant live switching between **English (`en-US`)**, **German (`de-DE`)**, and **Russian (`ru-RU`)** without restarting.
   - **Auto (Windows system) / Light / Dark** themes with Windows 11 `MicaBackdrop` and synchronized title bar buttons.
   - Built-in **About** page documenting all capabilities and every application setting in all three languages.
7. **Project Agent Skills & Local SQLite MCP Server**:
   - Project skills in `.agents/skills/`: `winui3-msix-dev`, `winui3-localization`, `sqlite-history-db`, and `windows-selection-hooks`.
   - Local Python SQLite MCP server in `tools/copyapp-db-mcp/` (registered via `.agents/plugins/copyapp-db-mcp/` and `.mcp.json`), automatically discovering the active `copyapp.db` (including relocated paths via `db_path.txt`).

---

## Project Structure

```text
CopyApp.sln
├── src/
│   ├── CopyApp.Core/           # Core business logic, SQLite repositories, evaluators, TTL retention
│   └── CopyApp/                # WinUI 3 + Windows App SDK 1.8 app, Win32 hooks, tray, MSIX manifest
├── tests/
│   └── CopyApp.Tests/          # 17 xUnit tests (core, SQLite, DB relocation, EN/DE/RU parity)
├── scripts/
│   ├── build-msix.ps1          # Self-contained MSIX build, WinRT manifest merge, 5-year dev signing
│   ├── Install-CopyApp.cmd     # One-click launcher for the GUI MSIX installer
│   └── Install-CopyApp.ps1     # GUI & CLI installer (Install / Repair / Uninstall)
├── tools/
│   └── copyapp-db-mcp/         # Local SQLite MCP server (Python 3.13 + uv + pytest)
├── .agents/
│   ├── skills/                 # 4 project-scoped agent skills
│   └── plugins/copyapp-db-mcp/ # Antigravity plugin config for the local DB MCP server
└── .mcp.json                   # Standard workspace MCP server configuration
```

---

## Build, Test & MSIX Packaging

### Prerequisites
- Windows 10/11 (`x64` or `ARM64`)
- `.NET 8 SDK`
- Windows 10/11 SDK (`makeappx.exe`, `signtool.exe`)
- `uv` (optional, for running the local SQLite MCP server and its Python tests)

### Commands

```powershell
# 1. Run core, SQLite, and 3-language localization parity tests
dotnet test tests/CopyApp.Tests/CopyApp.Tests.csproj -c Release

# 2. Run local SQLite MCP server tests
uv run --tls-ca-store system --directory tools/copyapp-db-mcp pytest -v

# 3. Build, package, and sign the self-contained MSIX (5-year dev certificate)
pwsh -File scripts/build-msix.ps1 -Configuration Release -Platform x64
```

### Installing on Windows

Running `scripts/build-msix.ps1` generates a ready-to-install bundle in `artifacts/msix/`:
- **`Install-CopyApp.cmd`** — opens the GUI installer with **Install**, **Repair** (preserves `copyapp.db` and `db_path.txt`), and **Uninstall** (with an option to remove the `CopyAppDev` certificate).
- **`CopyApp_1.0.0.0_x64.msix`** — signed self-contained WinUI 3 MSIX package.
- **`CopyAppDev.cer`** — local development signing certificate (valid for 5 years).

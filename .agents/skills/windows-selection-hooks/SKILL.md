---
name: windows-selection-hooks
description: >-
  Use when modifying CopyApp's global mouse/keyboard selection hooks, hybrid UI
  Automation / Ctrl+C text capture, exclusion enforcement, or Win32 clipboard access.
---

# Windows Selection Hooks & Safe Hybrid Capture

## Core Safety Rules

1. **Keep Hook Callbacks Fast**: `GlobalSelectionMonitor` (`WH_MOUSE_LL` / `WH_KEYBOARD_LL`) must never block or perform UIA/Clipboard/DB work inside the hook callback. Only inspect flags (`LLMHF_INJECTED` / `LLKHF_INJECTED`) and schedule the debounce timer.
2. **Evaluate App Lists First**: `HybridTextCaptureService` must check `AppListEvaluator` (Blacklist always wins) **before** calling UI Automation or sending `Ctrl+C`.
3. **Hybrid Capture Order**:
   - First query Windows UI Automation (`CUIAutomation8` -> `GetFocusedElement()`):
     - If `CurrentIsPassword != 0` and `BlockPasswordFields` is on, abort immediately.
     - Read `TextPattern.GetSelection()` (pattern ID `10014`).
   - Only fall back to `SendInput(Ctrl+C)` if UIA returned empty AND the foreground process is not a protected terminal (`WindowsTerminal`, `cmd`, `powershell`, `pwsh`, `conhost`, etc.) when `TerminalUiaOnly` is enabled.
4. **Strict Exclusions ("No Exceptions")**:
   - If text captured via `Ctrl+C` fallback matches ANY enabled `ExclusionRule`, immediately restore the prior clipboard text (or clear clipboard if it was empty) and do not write to SQLite.
5. **Win32 Clipboard API**: Use `Win32ClipboardHelper` (`OpenClipboard` / `CF_UNICODETEXT` with short retry loop) rather than `Windows.ApplicationModel.DataTransfer.Clipboard` so background/tray capture works reliably without an active foreground WinUI window.

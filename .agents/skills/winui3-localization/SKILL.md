---
name: winui3-localization
description: >-
  Use when adding, renaming, or auditing UI strings across CopyApp's three
  supported languages (English en-US, German de-DE, and Russian ru-RU).
---

# CopyApp 3-Language Localization Workflow

CopyApp ships with live runtime language switching backed by three standard `.resw` files:
- `src/CopyApp/Strings/en-US/Resources.resw`
- `src/CopyApp/Strings/de-DE/Resources.resw`
- `src/CopyApp/Strings/ru-RU/Resources.resw`

## Rules When Adding or Editing Strings

1. **Always update all three `.resw` files** in the same change using identical `name` keys (format: `<Area>_<Element>`, e.g. `Settings_DelayTitle`).
2. **Never leave empty `<value>` entries** or untranslated placeholders.
3. **Wire live updates**: Every WinUI 3 page and service (`MainWindow`, `TrayIconService`, `Views/*`) subscribes to `App.Coordinator.Localization.LanguageChanged` and re-applies text on the `DispatcherQueue` so switching languages never requires a restart.
4. **Verify parity** by running the automated localization test:
   ```powershell
   dotnet test tests/CopyApp.Tests/CopyApp.Tests.csproj --filter LocalizationResourceTests
   ```

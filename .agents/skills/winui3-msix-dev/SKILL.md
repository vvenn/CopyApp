---
name: winui3-msix-dev
description: >-
  Use when building, modifying, debugging, or packaging the CopyApp WinUI 3 and
  Windows App SDK 1.8 application into an MSIX installer on Windows.
---

# CopyApp WinUI 3 & MSIX Development

## Build & Package Commands

1. **Build Core & Tests**:
   ```powershell
   dotnet test tests/CopyApp.Tests/CopyApp.Tests.csproj -c Release
   ```
2. **Build WinUI 3 App (x64)**:
   ```powershell
   dotnet build src/CopyApp/CopyApp.csproj -c Release -p:Platform=x64
   ```
3. **Package & Sign MSIX**:
   ```powershell
   pwsh -File scripts/build-msix.ps1 -Configuration Release -Platform x64
   ```
   Output: `artifacts/msix/CopyApp_1.0.0.0_x64.msix` and dev certificate `artifacts/msix/CopyAppDev.cer`.

## Non-Negotiable Conventions

- **Never enable `<PublishTrimmed>true</PublishTrimmed>`** in `CopyApp.csproj`; trimming breaks WinRT/XAML metadata at runtime (`0xc000027b`).
- **Close Button (`X`) Behavior**: `MainWindow.AppWindow.Closing` must cancel close and call `AppWindow.Hide()` unless `App.ExitApplication()` explicitly invoked `AllowRealClose()`.
- **System Tray**: Use `H.NotifyIcon.WinUI` (`TrayIconService`) with `ContextMenuMode = ContextMenuMode.PopupMenu` so the context menu renders cleanly while the main window is hidden.
- **Themes & Mica**: Keep `MicaBackdrop` on `MainWindow` and route theme switches exclusively through `ThemeService.ApplyTheme(...)` so `AppWindowTitleBar` caption buttons stay synchronized in System/Light/Dark modes.
- **Autostart**: Keep `<uap5:StartupTask TaskId="CopyAppStartupTask" />` in `src/CopyApp/Package.appxmanifest` in sync with `StartupTaskService.StartupTaskId`.

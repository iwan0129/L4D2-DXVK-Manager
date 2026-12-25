---
name: settings-and-configuration
description: Use when changing persisted settings, configuration defaults, JSON serialization, or settings-driven UI updates.
---

# Settings and configuration

## Model and persistence

- `PatcherSettings` in `DXVKManager.Desktop/Services/SettingsService.cs` is the root
  persisted model. Keep each setting in the record rather than adding unrelated
  state elsewhere.
- `SettingsService` stores JSON at `%LOCALAPPDATA%\L4D2 LAA Patcher\settings.json`
  (`SettingsService.DataDirectory`). Every setter replaces the whole record with
  `Current with { ... }` and saves immediately.
- Preserve existing JSON property names. Treat the config file as user data: when
  adding a setting, give it a safe default so older files that omit it continue to
  load. `Load()` already falls back to defaults on `IOException` or `JsonException`.
- Current defaults: `KeepBackups = true`, `LaunchScriptName = "l4d2_laa.bat"`,
  `ReplaceOriginals = false`, `LaunchArguments = "-noms -steam"`.
- `WindowBounds` persists the last non-maximized geometry in DIPs; `MainWindow`
  reads it on render and writes it on close.

## Rules

- Do not read settings directly from disk elsewhere; go through `SettingsService`.
- `ReplaceOriginals` changes the meaning of `Inspect`/`Apply`/`Restore` in
  `PatchService` (staged vs in-place). Keep both branches consistent when touching
  either mode. Toggling the checkbox must re-evaluate the reported status, so
  `PatchTab.SetReplaceOriginals` calls `Refresh()` and the mode-dependent logic
  lives in the pure `PatchService.InspectStatuses`.
- The WebView2 user-data folder is derived from `SettingsService.DataDirectory`;
  keep it under the same per-user folder.

## Tests

Settings persistence is I/O-bound and currently untested. If you add schema or
default changes, add a round-trip test and run
`dotnet test DXVKManager.Desktop.Tests/DXVKManager.Desktop.Tests.csproj`.
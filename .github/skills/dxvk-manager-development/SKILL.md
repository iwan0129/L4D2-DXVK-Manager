---
name: dxvk-manager-development
description: Use when exploring or changing L4D2 DXVK Manager's PE patching, game discovery, staging, settings, desktop UI, logging, build, tests, or documentation.
---

# L4D2 DXVK Manager development

## Project boundaries

- `Core/` contains the PE layer, game discovery, staging mirror, and logging. It has no project file: its sources are compiled directly into the desktop app and the test project via `<Compile Include="..\Core\**\*.cs" />`. Keep it free of WPF and Blazor dependencies.
- `DxvkManager.Desktop/` hosts the WPF borderless window, the Blazor WebView UI, patch orchestration (`Services/PatchService.cs`), persisted settings (`Services/SettingsService.cs`), and the TypeScript interop sources under `Scripts/`.
- `DxvkManager.Desktop.Tests/` contains the MSTest PE suite and the `JavaScript/` node --test suite for the compiled interop.
- `README.md` is the user-facing feature/setup guide. `docs/CODEBASE.md` documents the code map and data flow; update them when behavior or architecture changes.

## Specialized skills

- PE patching, backups, and restore: `.github/skills/laa-patching/SKILL.md`
- Steam discovery, staging tree, and launch options: `.github/skills/game-discovery-and-staging/SKILL.md`
- Configuration defaults and persistence: `.github/skills/settings-and-configuration/SKILL.md`
- WPF chrome, WebView2 host, and Windows integration: `.github/skills/windows-desktop-integration/SKILL.md`

## Preserve the safety model

- Never destroy the originals: staged mode mirrors the game folder into `.laapatched` with hard links; in-place mode keeps `.laabak` backups. Any new patch path must honor both.
- The launch script (`l4d2_laa.bat`) re-copies patched images before every launch so Steam "verify integrity" cannot undo the patch. Keep the `%command%` launch-option contract intact.
- The startup log is bounded (`Core/Diagnostics/BoundedFileLogger.cs`, 10 MB cap); keep new diagnostics bounded too.

## Build and verification

- TypeScript assets live in `DxvkManager.Desktop/Scripts/` and are compiled by the `BuildTypeScript` MSBuild target; `wwwroot/app.js` is a build artifact and must stay untracked.
- Build with `dotnet build DxvkManager.Desktop/DxvkManager.Desktop.csproj`.
- Run the .NET suite with `dotnet test DxvkManager.Desktop.Tests/DxvkManager.Desktop.Tests.csproj` and the interop suite with `npm test --prefix DxvkManager.Desktop`.
- Publish is single-file, self-contained `win-x64`; keep `IncludeAllContentForSelfExtract` — removing it breaks the published exe at startup.
- CI (`.github/workflows/ci.yml`) runs npm ci/build/test plus the .NET build and tests; releases (`.github/workflows/release.yml`) are tag-driven (`v*`) and upload `L4D2-DXVK-Manager-<version>-win-x64.zip`.
# L4D2 DXVK Manager

[![CI](https://github.com/iwan0129/L4D2-DXVK-Manager/actions/workflows/ci.yml/badge.svg)](https://github.com/iwan0129/L4D2-DXVK-Manager/actions/workflows/ci.yml)

<p align="center">
  <img src="DXVKManager.Desktop/Resources/DXVKManager.png" alt="L4D2 DXVK Manager logo" width="144">
</p>

<p align="center">
  <strong>A LargeAddressAware and DXVK manager for Left 4 Dead 2</strong><br>
  Patches the game's 32-bit binaries with the LAA flag so the engine can address
  more than 2 GB of memory — which is what keeps the game stable when many
  high-resolution mods are loaded. It also installs
  <a href="https://github.com/doitsujin/dxvk/releases">DXVK</a> beside the
  patch, so the 32-bit Direct3D 9 game runs on Vulkan for better stability and
  lower memory use with heavy mod loads, tracks the newest DXVK release and
  offers to update an installed wrapper, wires up the Steam launch options that
  re-apply the patch on every launch, and validates the launch path before
  starting the game.
</p>

The app never destroys the original game files: by default it patches a
hard-linked staging tree inside the game folder and can also emit a
Steam launch option that re-applies the patch on every launch, so Steam's
"verify integrity of game files" cannot undo it.

> Unofficial fan-made tool. Left 4 Dead 2 is a trademark of Valve Corporation.
> This project is not affiliated with or endorsed by Valve.

## App preview

<p align="center">
  <img src="Images/Screenshot-v1.1.5.png" alt="L4D2 DXVK Manager showing the Patch tab with LAA binaries, launch options and DXVK controls" width="1000">
</p>

## Contents

- [Features](#features)
- [Comparisons](#comparisons)
- [Requirements](#requirements)
- [Build](#build)
- [Run](#run)
- [Publish](#publish)
- [Architecture](#architecture)
- [Configuration](#configuration)
- [Testing](#testing)
- [Codebase guide](#codebase-guide)

## Features

- **Game auto-discovery** — finds the Steam install via the registry
  (`HKLM\SOFTWARE\WOW6432Node\Valve\Steam` and the `CurrentUser` keys), then walks
  every library folder from `config\libraryfolders.vdf` looking for
  `steamapps\common\Left 4 Dead 2`. A manual directory override is available.
- **PE inspection** — reports each target binary as `patched`, `unpatched`,
  `missing`, `not 32-bit` or `unreadable`, with the current `DllCharacteristics`
  value and the offset it was read from.
- **LAA patching** — sets the `IMAGE_DLLCHARACTERISTICS_LARGE_ADDRESS_AWARE`
  (`0x0020`) flag in the optional header of `left4dead2.exe` and `bin\engine.dll`.
  Patching is idempotent; already-patched binaries are reported, not re-written.
- **Backups** — every in-place patch keeps a `.laabak` copy of the original
  binary (configurable), and restore simply copies it back.
- **Staging tree** — with `ReplaceOriginals` off (the default), the app builds
  `<game>\.laapatched` as an NTFS hard-link mirror of the whole game folder and
  writes the patched binaries into it. Several gigabytes cost directory entries,
  not disk space, and the originals are never touched.
- **Launch script workaround** — generates `l4d2_laa.bat` in the game folder,
  which copies the patched images (`.laapatched` suffix) back over the game
  files before launching, plus the ready-made Steam launch option
  `"<game>\l4d2_laa.bat" %command%`.
- **Direct launch** — can start the patched executable itself with configurable
  launch arguments (default `-noms -steam`). With *Replace the original
  binaries* off, the Launch button stays disabled until a valid patched tree is
  installed and re-checks on click, and the launch runs the staged executable;
  with it on, the launch runs the in-place patched game file and never builds
  the tree, so the button is enabled as soon as the game folder is found.
- **Steam launch options reader** — `Load Steam options` reads the per-game
  launch options Steam has stored for AppID 550
  (`%LOCALAPPDATA%\Steam\userdata\<id>\config\config.vdf`) and fills the launch
  argument field with them, so a direct launch uses the same options as a
  Steam launch.
- **DXVK** — resolves the newest published DXVK release of the selected build
  from the GitHub API, downloads its archive, extracts only the 32-bit
  `x32/d3d9.dll` wrapper (the game is 32-bit) into the patch folder —
  `.laapatched` when a patched tree exists, otherwise the game folder next to
  `left4dead2.exe` — and writes a `dxvk.conf` beside it with
  `d3d9.maxFrameLatency = 1`, `dxvk.enableNvLowLatency2 = True` and
  `d3d9.adapterGroups = True`. When the
  API cannot be reached the installer
  falls back to the pinned release and says so in the result message. An
  existing install is never downgraded: the version is recorded in a
  `dxvk.version` side-car and the install is skipped when it is not newer. The
  **DXVK build** selector picks between upstream
  [doitsujin/dxvk](https://github.com/doitsujin/dxvk/releases) and the gplasync
  fork [Digger1955/dxvk-all](https://github.com/Digger1955/dxvk-all/releases);
  the choice is persisted, the fork ships a zip archive instead of a tarball,
  enables `dxvk.enableAsync` itself and gets an extra `dxvk.allowFse = False`
  line. On start the selector shows the build the game folder actually holds,
  taken from the version marker, and an install
  re-selects the build it wrote. The recorded build is part of the version
  marker, so a different build always offers a **Switch** rather than an update,
  and the downgrade guard only compares versions within the same build. The
  Patch tab shows whether DXVK is already installed, offers Install/Remove and a
  **Check for update** button that compares the recorded version with the newest
  release; the install button is enabled for a first install and whenever a check
  reports a newer release, and disabled while the installed wrapper is current.
  Remove deletes the wrapper, the configuration and the version marker. The
  install overlay reports real download progress in bytes and percent
  (`3.1 MB / 17.8 MB (17%)`), a stalled connection fails after 30 seconds with a
  clear message instead of hanging, and every step is appended to the bounded
  startup log.
- **Responsive UI** — every long operation (building the patched tree, patching
  binaries, launching, DXVK install/remove, refresh) runs off the UI thread and
  shows a progress overlay with the current phase, percentage and file.
  "Apply to all" builds the patched tree first when the folder variant is in
  use, so every copy is handled consistently.
  **Revert** and **Revert all** undo the patch, enabled only when the current
  mode has something to undo — the staged copy, or the backup taken in place.
- **Settings persistence** — game override, backups, launch script name, launch
  arguments, replace-originals mode and window geometry are stored in
  `%LOCALAPPDATA%\L4D2 LAA Patcher\settings.json` — the data folder keeps its
  pre-rename name so existing settings survive the upgrade.
- **Bounded logging** — a 10 MB-capped log file in the data directory, trimmed
  instead of growing unbounded.
- **About tab** — an in-app summary of what the patcher does (LAA patching,
  patched tree, DXVK, launch handling, Steam options) plus the running version.

## Comparisons

Both DXVK builds are installed the same way — the same 32-bit `x32/d3d9.dll`
goes into the same place, and both write the same three base `dxvk.conf` lines.
What differs is where the wrapper comes from and which extra settings the fork
needs. No benchmarks were run for this table; the notes are qualitative.

### DXVK builds

| Build | Advantages | Trade-offs |
|---|---|---|
| **Upstream DXVK** ([doitsujin/dxvk](https://github.com/doitsujin/dxvk/releases)) | The reference wrapper, published as a `tar.gz` and tracked at the newest release, so it updates on its own. Needs no extra configuration beyond the shared base lines and does not show the gplasync alt-tab blackout. | No async graphics pipeline, so first-use stutter and 1% lows are whatever the base wrapper produces. |
| **DXVK-ALL (gplasync)** ([Digger1955/dxvk-all](https://github.com/Digger1955/dxvk-all/releases)) | Enables its async graphics pipeline by default, which targets first-use stutter and 1% lows rather than average FPS. Needs `dxvk.allowFse = False` to stay windowed across alt-tab. | Ships a `zip` archive and is pinned to version 2.6.10, so it does not track upstream releases. The async pipeline costs a larger shader cache. |

Switching between the two builds is always offered and is never treated as a
downgrade, because their version numbers are not comparable.

### DXVK configuration

| Setting | Written for | Advantages | Trade-offs |
|---|---|---|---|
| `d3d9.maxFrameLatency = 1` | both builds | Keeps the D3D9 queue short, so input lag stays low. | Can trade a little average throughput for latency. |
| `dxvk.enableNvLowLatency2 = True` | both builds | Lets NVIDIA drivers apply their low-latency path. | No effect on non-NVIDIA hardware. |
| `d3d9.adapterGroups = True` | both builds | Exposes multi-adapter configurations correctly to the 32-bit game. | None in practice for single-GPU systems. |
| `dxvk.allowFse = False` | gplasync only | Stops the fork from handing the Vulkan driver an exclusive-fullscreen request while the D3D9 swapchain is windowed, which is what showed up as a black screen after an alt-tab. | Keeps the game windowed even when a fullscreen request is made. |

Upstream never receives the extra key, so its `dxvk.conf` holds only the three
base lines.

## Requirements

- Windows 10 (17763+) x64
- [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0) for building
- WebView2 Runtime (preinstalled on Windows 11 and current Windows 10)
- Left 4 Dead 2 (Steam AppID 550)

## Build

```powershell
dotnet restore DXVKManager.slnx
dotnet build DXVKManager.Desktop/DXVKManager.Desktop.csproj --configuration Release
```

## Run

```powershell
dotnet run --project DXVKManager.Desktop/DXVKManager.Desktop.csproj
```

## Publish

```powershell
dotnet publish DXVKManager.Desktop/DXVKManager.Desktop.csproj `
  --configuration Release --runtime win-x64 --self-contained true `
  --output publish
```

The app publishes as a single self-contained executable
(`PublishSingleFile`, `IncludeAllContentForSelfExtract`). The produced binary is
`L4D2 DXVK Manager.exe`; the assembly and project names use the space-free
`DXVKManager` spelling so MSBuild and shell paths stay simple.

## Architecture

```
DXVKManager.slnx
├── Core/                      # patching logic, no WPF/Blazor dependencies
│   ├── Pe/
│   │   ├── PeImage.cs         # PE parsing + DllCharacteristics flag editing
│   │   ├── DXVKManager.cs      # Inspect / Apply / Restore with .laabak backups
│   │   └── PeTargetStatus.cs  # per-binary state record
│   ├── Archive/
│   │   ├── TarArchive.cs      # minimal tar reader for the upstream DXVK archive
│   │   └── ZipArchive.cs      # zip reader for the gplasync DXVK archive
│   ├── Game/
│   │   ├── SteamLocator.cs    # registry + libraryfolders.vdf discovery
│   │   ├── SteamLaunchOptions.cs # reads AppID 550 launch options from config.vdf
│   │   ├── L4D2Targets.cs     # AppID 550, target binary list
│   │   ├── GameTreeMirror.cs  # NTFS hard-link staging mirror
│   │   ├── PatchProgress.cs   # progress record reported during staging/patching
│   │   ├── DXVK.cs            # DXVK download/extract/remove for the patch folder
│   │   ├── DXVKRelease.cs     # resolves the newest DXVK release from the GitHub API
│   │   ├── DXVKVariant.cs     # upstream vs gplasync: repo, packaging, tags, assets
│   │   └── DXVKVersion.cs     # dotted-version compare used by the downgrade guard
│   └── Diagnostics/
│       └── BoundedFileLogger.cs
├── DXVKManager.Desktop/        # WPF shell + Blazor WebView UI
│   ├── Services/
│   │   ├── PatchService.cs    # staging, launch script, launch, restore
│   │   └── SettingsService.cs # persisted PatcherSettings
│   ├── Components/            # Home, PatchTab, LaunchOptionTab, AboutTab, ProgressOverlay
│   ├── MainWindow.xaml(.cs)   # window chrome, bounds persistence
│   ├── Scripts/app.ts         # TypeScript interop source (compiled to wwwroot)
│   └── wwwroot/               # Blazor UI (index.html, app.css, app.js)
└── DXVKManager.Desktop.Tests/  # MSTest unit tests + JavaScript interop tests
```

Key design decisions:

- **`Core` is UI-free.** All patching, discovery and mirroring live in plain
  classes compiled into both the app and the test project, so the PE logic is
  testable without WPF.
- **Staging over in-place patching.** The default mode leaves the game folder's
  real binaries untouched; the patched images live in `.laapatched`.
- **Hard links, not copies.** `GameTreeMirror.BuildAsync` recreates the staging tree
  as hard links, so rebuilds are cheap and the game's multi-GB content is not
  duplicated.
- **Launch script for Steam verify.** Because "verify integrity" restores the
  depot's original binaries, the generated `l4d2_laa.bat` re-copies the patched
  images before every launch via the `%command%` launch option.
- **DXVK beside the patch, not the game.** The wrapper is written into
  `.laapatched` when a patched tree exists, so removing or rebuilding the patch
  also removes DXVK and the game folder never gains a stray `d3d9.dll`.
- **Newest DXVK release, pinned fallback.** The installer asks GitHub for the
  newest release and only falls back to the pinned version when that request
  fails, so the wrapper tracks upstream without a code change; the `dxvk.version`
  side-car keeps a manual install from being downgraded.
- **Two DXVK builds, one installer.** Upstream DXVK and the gplasync fork differ
  only in repository, archive packaging and release naming, all captured by
  `DXVKVariant`; the recorded build stops the app from silently switching a user
  back, and the downgrade guard never compares versions across builds.

## Configuration

Settings are stored in `%LOCALAPPDATA%\L4D2 LAA Patcher\settings.json`:

| Setting | Default | Meaning |
|---|---|---|
| `GameDirectoryOverride` | auto-detected | Manual game folder, wins over discovery |
| `KeepBackups` | `true` | Keep `.laabak` copies on in-place patches |
| `LaunchScriptName` | `l4d2_laa.bat` | Generated launch script name |
| `ReplaceOriginals` | `false` | Patch in place instead of staging |
| `LaunchArguments` | `-noms -steam` | Arguments for direct launches |
| `DxvkVariant` | `upstream` | DXVK build the installer selects (`upstream` or `gplasync`) |
| `Bounds` | — | Last window geometry (DIPs) |

## Testing

```powershell
dotnet test DXVKManager.Desktop.Tests/DXVKManager.Desktop.Tests.csproj
npm test --prefix DXVKManager.Desktop   # TypeScript interop tests (node --test)
```

The .NET suite covers PE parsing (PE32 and PE32+ offsets), flag setting and
idempotency, non-PE rejection, and the full apply → backup → restore cycle;
DXVK install/remove/inspect, the `.laapatched` install-location rule,
byte-level download progress and the stall timeout, newest-release resolution
with its pinned fallback and downgrade guard, the per-step DXVK log, and the
gplasync variant's tag parsing, asset selection, zip extraction and version
marker; the
hard-link mirror's progress reporting; and the Steam launch-option reader. The npm suite runs
`tsc` and then tests the compiled `wwwroot/app.js`.

## Codebase guide

See [docs/CODEBASE.md](docs/CODEBASE.md) for a file-by-file walkthrough.

## CI and releases

- `.github/workflows/ci.yml` — restore, build, test and vulnerability check on
  every push to `main` and every pull request.
- `.github/workflows/release.yml` — on a `v*` tag (or manual dispatch) publishes
  a self-contained `win-x64` zip and creates a GitHub release.
- `.github/skills/` — agent skills describing the project's conventions.
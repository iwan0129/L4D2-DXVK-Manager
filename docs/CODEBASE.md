# L4D2 DXVK Manager — Codebase Documentation

Reference documentation for the L4D2 DXVK Manager codebase: what each project does, how
the patching pipeline flows, and how the desktop application is wired together.

> The user-facing feature documentation lives in [README.md](../README.md); this document
> focuses on the internal structure and design.

---

## Contents

- [1. Overview](#1-overview)
- [2. Solution layout](#2-solution-layout)
- [3. The PE patching layer](#3-the-pe-patching-layer-corepe)
- [4. Game discovery and staging](#4-game-discovery-and-staging-coregame)
- [5. The desktop application](#5-the-desktop-application-dxvkmangerdesktop)
  - [5.1 Startup & single instance](#51-startup--single-instance-appxamlcs)
  - [5.2 The window chrome](#52-the-window-chrome-mainwindowxamlcs)
  - [5.3 Services](#53-services-services)
  - [5.4 The Blazor UI](#54-the-blazor-ui-wwwroot)
- [6. End-to-end patch flow](#6-end-to-end-patch-flow)
- [7. Notable design decisions](#7-notable-design-decisions)
- [8. Build, run, test](#8-build-run-test)
- [9. Testing](#9-testing-dxvkmangerdesktop-tests)

## 1. Overview

L4D2 DXVK Manager is a single-surface Windows desktop app: a WPF window hosting a
Blazor WebView UI that patches Left 4 Dead 2's 32-bit binaries with the
`LargeAddressAware` flag, installs and updates the DXVK Vulkan wrapper beside the
patch, and manages the Steam launch options that re-apply both.

| Layer | Technology | Purpose |
|---|---|---|
| **UI** | WPF window + **Blazor WebView for WinForms** | Inspect targets, patch/restore, build staging tree, write launch script, launch the game |
| **Services** | Plain C# singletons | Bind the PE layer to the resolved game directory; persist settings |
| **Core** | UI-free C# classes | PE parsing/patching, Steam discovery, hard-link mirroring, logging |

The app runs `asInvoker` (see `Resources\app.manifest`) and does not need elevation:
the game folder and `%LOCALAPPDATA%` are user-writable in the normal case.

---

## 2. Solution layout

Solution file: `DXVKManager.slnx`.

```
Core/                              # Shared, UI-free patching logic (no .csproj)
├── Archive/
│   ├── TarArchive.cs              # streaming tar reader for the upstream DXVK archive
│   └── ZipArchive.cs              # zip reader for the gplasync DXVK archive
├── Diagnostics/
│   └── BoundedFileLogger.cs       # 10 MB-capped append-only log
├── Game/
│   ├── SteamLocator.cs            # registry + libraryfolders.vdf discovery
│   ├── SteamLaunchOptions.cs      # reads AppID 550 options from config.vdf
│   ├── L4D2Targets.cs             # AppID 550, target binary list, inspect helper
│   ├── GameTreeMirror.cs          # NTFS hard-link staging mirror, progress-aware
│   ├── PatchProgress.cs           # progress record for staging and patching
│   ├── DXVK.cs                    # DXVK wrapper install / inspect / remove
│   ├── DXVKRelease.cs             # newest-release resolution from the GitHub API
│   ├── DXVKVariant.cs             # upstream vs gplasync: tags, asset pick, URLs
│   └── DXVKVersion.cs             # dotted-version comparison for the downgrade guard
└── Pe/
    ├── PeImage.cs                 # PE parse + DllCharacteristics editing
    ├── LaaPatcher.cs               # Inspect / Apply / Restore, .laabak backups
    └── PeTargetStatus.cs          # per-binary state record

DXVKManager.Desktop/                # WPF + Blazor WebView host application (WinExe)
├── Services/
│   ├── PatchService.cs            # staging, launch script, launch, restore
│   └── SettingsService.cs         # persisted PatcherSettings JSON
├── Components/                    # Home, PatchTab, LaunchOptionTab, AboutTab, ProgressOverlay
├── MainWindow.xaml(.cs)           # borderless chrome, bounds persistence
├── Scripts/app.ts                 # TypeScript interop source
├── package.json / tsconfig.json   # TypeScript build configuration
├── Install-TypeScript.ps1         # bootstraps Node.js + npm dependencies
├── wwwroot/                       # Blazor UI (index.html, app.css, compiled app.js)
└── Resources/                     # DXVKManager.ico, app.manifest

DXVKManager.Desktop.Tests/          # MSTest suite for the PE layer and DXVK
└── JavaScript/                    # node --test suite for the compiled interop
```

Key project facts:

- **`Core`** has no project file — it is a folder of C# sources compiled directly
  into the desktop app (`<Compile Include="..\Core\**\*.cs" Link="Core\..." />` in
  `DXVKManager.Desktop.csproj`) and referenced by the test project the same way. It
  depends on nothing but the BCL and `Microsoft.Win32` (registry).
- **`DXVKManager.Desktop`** targets `net11.0-windows10.0.17763.0`, publishes as a
  single self-contained `win-x64` executable, and exposes internals to the tests
  via `InternalsVisibleTo`.
- **`Directory.Packages.props`** centralises package versions; **`NuGet.Config`**
  adds the `github` feed used for shared packages.

---

## 3. The PE patching layer (`Core/Pe`)

### 3.1 `PeImage.cs`

Parses a PE image in memory and exposes the one field that matters:
`DllCharacteristics` in the optional header.

- Validates `MZ`, the `e_lfanew` pointer and the `PE\0\0` signature; anything else
  throws `InvalidDataException`.
- `DllCharacteristicsOffset` is derived from the optional-header magic:
  `+70` for PE32 (`0x010B`), `+68` for PE32+ (`0x020B`).
- `Is32Bit` checks the machine field against `MachineI386` (`0x014C`).
- `TrySetLargeAddressAware` ORs in `LargeAddressAwareFlag` (`0x0020`), returns
  `false` when the flag is already set (idempotency), and produces the patched
  byte array without touching the file.

### 3.2 `LaaPatcher.cs`

File-level operations built on `PeImage`:

- `Inspect(path)` → `PeTargetStatus` (see below); never throws for missing files.
- `Apply(path, keepBackup)` → `PatchOutcome`. Writes the patched image, keeping a
  `<path>.laabak` copy of the original when `keepBackup` is true. Returns
  `Changed = false` with "Already patched." when the flag is present.
- `Restore(path)` → copies `.laabak` back over the binary.
- `BackupSuffix` is the constant `".laabak"`.

### 3.3 `PeTargetStatus.cs`

Immutable record describing one binary: existence, 32-bitness, current LAA state,
`DllCharacteristics` value, the offset it was read from, file size, and an optional
`Error`. `Patchable` and `ShortState` derive the UI-facing state
(`patched` / `unpatched` / `missing` / `not 32-bit` / `unreadable`).

---

## 4. Game discovery and staging (`Core/Game`)

### 4.1 `SteamLocator.cs`

- `InstallPathFromRegistry()` reads `InstallPath` from
  `HKLM\SOFTWARE\WOW6432Node\Valve\Steam`, then `HKLM\SOFTWARE\Valve\Steam`, then
  `HKCU\SOFTWARE\Valve\Steam`, returning the first existing directory.
- `GetLibraryFolders(installPath)` parses `config\libraryfolders.vdf` line by
  line, taking the **last quoted token** of each line as the library path
  (un-escaping `\\`), and always includes the install path itself.

### 4.2 `L4D2Targets.cs`

- `AppId = 550`, `GameFolderName = "Left 4 Dead 2"`.
- `FindGameDirectory()` walks every library folder looking for
  `<library>\steamapps\common\Left 4 Dead 2\left4dead2.exe`.
- `GetTargetPaths()` returns the patch list in report order:
  `left4dead2.exe` (the process image that decides the 2 GB limit) and
  `bin\engine.dll` (loaded into the same process).

### 4.3 `SteamLaunchOptions.cs`

`Read(steamInstallPath, appId)` returns the launch options Steam stored for one
game, or `null`. It scans `<install>\userdata\<id>\config\config.vdf` for every
`<id>` folder and takes the last quoted token of each `LaunchOptions` line under
the matching `"apps"<appId>` node, so options set for CS2 or another AppID are
never picked up. `PatchService.ReadSteamLaunchOptions` feeds this to the
Patch tab's *Load Steam options* button.

### 4.4 `GameTreeMirror.cs`

`BuildAsync(source, destination, skipRootEntries, progress, cancellationToken)`
deletes and recreates `destination` as an NTFS **hard-link** mirror of `source`,
skipping the staging folder itself and other patcher artefacts. Files that must
differ from the originals are replaced by the caller with real copies before
patching. This makes the staging tree cost directory entries instead of
gigabytes.

The counting and hard-link walks run off the calling thread and stop as soon as
the optional `CancellationToken` is signalled, while progress is reported once
per mirrored file.

---

## 5. The desktop application (`DXVKManager.Desktop`)

### 5.1 Startup & single instance (`App.xaml.cs`)

- A per-user named `Mutex` (`DXVKManager.<domain>.<user>`) enforces a single
  instance; a second launch logs and exits.
- Registers `AddWindowsFormsBlazorWebView`, then `PatchService` and
  `SettingsService` as singletons, loads settings, and shows `MainWindow`.
- `DispatcherUnhandledException` is handled: the exception is appended to
  `startup.log` and shown in a message box instead of crashing.
- All diagnostics go through `BoundedFileLogger` to
  `%LOCALAPPDATA%\L4D2 LAA Patcher\startup.log`.

### 5.2 The window chrome (`MainWindow.xaml.cs`)

Borderless WPF window with custom min/max/close buttons, modelled on the
SensorOverlay chrome:

- **WebView2 placeholder during resize** — `WM_SIZING` hides the WebView and shows
  a plain placeholder; `WM_EXITSIZE_MOVE` restores it, because WebView2 does not
  redraw cleanly frame by frame while resizing.
- **`WM_GETMINMAXINFO`** clamps the window to the monitor work area (so a
  borderless maximized window does not cover the taskbar) and re-applies
  `MinWidth`/`MinHeight`, which WPF drops once min/max info is claimed.
- **Bounds persistence** — non-maximized geometry is tracked in `normalBounds`
  and saved on close; `OnContentRendered` restores it or centres the designed
  940×640 size on the monitor work area. The window is briefly maximized at
  `OnSourceInitialized` so WPF does not lay it out at the work-area size before
  the WebView2 host exists.
- The Blazor file provider is overridden to serve `wwwroot` from the executable
  directory, which is required for single-file publishing.

### 5.3 Services (`Services`)

**`SettingsService`** — persists `PatcherSettings` as indented JSON to
`%LOCALAPPDATA%\L4D2 LAA Patcher\settings.json` (the folder keeps its pre-rename name so existing data survives the upgrade). Every setter replaces the whole
record and saves. Corrupt or unreadable files fall back to defaults. Defaults:
`KeepBackups = true`, `LaunchScriptName = "l4d2_laa.bat"`,
`ReplaceOriginals = false`, `LaunchArguments = "-noms -steam"`,
`DxvkVariant = "upstream"`.

**`PatchService`** — the orchestrator between Core and the UI:

- `ResolveGameDirectory()` — settings override first, then `L4D2Targets.FindGameDirectory()`.
- `Inspect(gameDirectory)` — reports the binaries the game would actually run,
  following the current mode: with `ReplaceOriginals` on it reads the in-place
  files, otherwise the staged copies when they exist and the originals otherwise.
  `InspectStatuses(gameDirectory, replaceOriginals)` is the same logic as a pure
  static helper, so toggling the checkbox re-evaluates the status instead of
  keeping the previous mode's reading.
- `ApplyAsync(gameDirectory, path)` — staged mode patches the copy under
  `.laapatched`; replace mode patches in place (with backups) and keeps a
  `.laapatched` copy next to the binary for the launch script.
- `BuildStagingAsync(gameDirectory)` — rebuilds the hard-link mirror via
  `GameTreeMirror.BuildAsync`, then for each target deletes the hard link, copies the
  real file in, and patches it without backups (the tree is disposable).
  Returns `StagingResult(directory, patchedCount, problems)`.
- `StagingIsCurrent(gameDirectory)` — true when every staged target exists and
  carries the LAA flag.
- `CanLaunch` / `LaunchNeedsBuild` — the static gates behind the Launch button:
  the former decides whether it is enabled, the latter whether a click must
  refuse because the folder-variant tree is missing or stale.
- `LaunchTarget(gameDirectory, replaceOriginals)` — pure helper naming the
  executable to start and its working directory: the game file itself in replace
  mode, the staged copy and the staging directory otherwise.
- `LaunchPatchedAsync(gameDirectory, arguments, replaceOriginals)` — with
  `replaceOriginals` off it rebuilds staging if stale, then starts the staged
  `left4dead2.exe` with the staging directory as working directory; with it on
  it starts the in-place patched game file with the game directory as working
  directory and never builds the staged tree.
- `RestoreAsync(gameDirectory, path)` — staged mode deletes the staged copy; replace
  mode restores from `.laabak` and removes the `.laapatched` copy.
- `BuildLaunchScript` / `WriteLaunchScriptAsync` — generates `l4d2_laa.bat`, which
  copies every `.laapatched` image back over its target before running `%*`.
  `BuildLaunchOption` returns the Steam launch-option string
  `"<game>\l4d2_laa.bat" %command%`.
- `SteamLaunchArguments()` — static helper returning
  `SteamLaunchOptions.Read` over the resolved Steam install path and
  `L4D2Targets.AppId`; the Patch tab's *Load Steam options* button fills the
  launch-argument field from it.
- `DXVKDirectory` — resolves where DXVK belongs: `.laapatched` when a patched
  tree exists in folder mode, otherwise the game folder. The
  `replaceOriginals` overload ignores a leftover staged tree, because the game
  file is the one that runs.
- `InspectDXVK` / `CheckDXVKUpdateAsync` / `InstallDXVKAsync` / `RemoveDXVK` — thin wrappers over
  `DXVKInstaller`, all routed through the mode-aware `DXVKDirectory` using the
  current `ReplaceOriginals` setting. `DxvkVariant` / `SetDxvkVariant` carry the
  build the DXVK card installs; the selection is persisted, so reopening the app
  never silently moves a folder from one build to the other. `PatchService` also supplies the `Action<string>` log sink that routes
  every DXVK step to the bounded `startup.log`.
  The wrapper's configuration is per variant: `DXVKVariant.ConfLines` returns the
  shared `DXVKInstaller.BaseConfLines` for upstream and appends
  `dxvk.allowFse = False` for gplasync, because the fork exchanges fullscreen state
  when the window loses focus and that leaves Left 4 Dead 2 in exclusive fullscreen
  with a black screen after an alt-tab. `DXVKInstaller.ConfText(variant)` renders it;
  the parameterless `ConfText` keeps the upstream text for callers that install the
  default variant.

**`DXVKVariantSelection`** (`DXVKManager.Desktop/Services/DXVKVariantSelection.cs`) — decides
which build the DXVK card's **DXVK build** dropdown shows on a refresh. With a wrapper
installed the answer comes from the variant recorded in `dxvk.version`, so the dropdown never
shows a stale choice; without one it falls back to the persisted setting. The result also says
whether the folder's variant was taken over: `PatchTab` persists that value and remembers it,
and re-seeds only when the recorded variant changes, so a manual pick survives the refreshes
that unrelated operations trigger and an install re-seeds to the build just written.
- `BuildStagingAsync`, `ApplyAsync` and `LaunchPatchedAsync` accept an optional
  `IProgress<PatchProgress>` so the UI can report phase, count and current file.
- Every entry point above is asynchronous and takes a CancellationToken; the file and network work is awaited rather than blocking the calling thread.

**`DXVKInstaller`** (`Core/Game/DXVK.cs`) — installs DXVK's Direct3D 9 wrapper
into the patch folder. `Inspect` reports whether `d3d9.dll`, `dxvk.conf` and the
`dxvk.version` marker are present, plus the recorded version and variant;
`Install` downloads the resolved release archive, unpacks it according to the
variant's `ArchiveKind` — `TarArchive` behind a `GZipStream` for upstream,
`ZipArchive` for gplasync — pulls the single `x32/d3d9.dll` member out into a
temp directory, copies it over `<dir>\d3d9.dll`, writes `ConfText` to
`<dir>\dxvk.conf` and the release version to `<dir>\dxvk.version`. `Remove`
deletes all three. `CheckUpdate` resolves the newest release, reads the recorded
version and returns a `DXVKUpdateState` telling the UI whether installing would
add, switch or upgrade the wrapper; an unreadable marker counts as the oldest
version, so no case can offer a downgrade. The `dxvk.version` marker holds the
version on line one and, for every variant but upstream, the variant id on line
two, so markers written before variants existed stay byte-identical and still
read as upstream. The generated
configuration carries exactly three settings: `d3d9.maxFrameLatency = 1`,
`dxvk.enableNvLowLatency2 = True` and `d3d9.adapterGroups = True`. The constructor
takes an optional `Func<Stream>` archive factory and an optional
`DXVKReleaseResolver`, which are the seams the unit tests use to feed a
synthetic archive and a canned API response instead of the network.

**`DXVKReleaseResolver`** (`Core/Game/DXVKRelease.cs`) — asks the variant's
`LatestReleaseUrl` (`https://api.github.com/repos/doitsujin/dxvk/releases/latest`
by default) for `tag_name` without a token, with a `User-Agent` and a 30-second
timeout, and hands the payload to `DXVKVariant.ParseRelease`. `TryLatestAsync`
awaits the HTTP call.
`TryLatestAsync` returns `null` on any network, timeout or JSON failure — but
rethrows when the caller's own `CancellationToken` was signalled, so cancellation
is never reported as a lookup failure — and
`DXVKInstaller.ResolveReleaseAsync` then uses the variant's pinned version and
reports it as `pinned fallback release v<version>` so the install message names
the source. `DXVKVersion.IsNewer` compares dotted numeric versions; when the
marker holds a version that is not older than the resolved one, `InstallAsync`
succeeds without touching the files — but only when the recorded variant is the
selected one, so switching builds is never blocked by the guard. Both the resolver and the installer accept an
`Action<string>` log sink, so every step — lookup, resolution, download size and
completion, extraction, the written paths, removals and failures — lands in the
bounded startup log.

`InstallAsync`, `CheckUpdateAsync` and `ResolveReleaseAsync` await the release
lookup and the download instead of blocking the calling thread, and take a
`CancellationToken` that aborts an in-flight install.
`InstallAsync` also accepts an `IProgress<PatchProgress>`. The response body is copied
to a temporary file by `DXVKInstaller.CopyWithProgressAsync`
is the blocking wrapper) in `ChunkSize` (64 KB)
chunks, reporting downloaded bytes after every chunk with a `Label` such as
`3.1 MB / 17.8 MB (17%)`; the overlay shows that label instead of the item
counters. Each chunk read runs under a 30-second `ReadTimeout`, so a stalled
connection fails with "The DXVK download stalled…" instead of hanging the
overlay. The overall `HttpClient` budget is `DownloadTimeout`, 15 minutes, which
covers an ~18 MB archive even below ~25 KB/s. The temporary file lives inside
the installer's temp directory and is removed with it.

**`DXVKVariant`** (`Core/Game/DXVKVariant.cs`) — the upstream and gplasync
builds as data: repository, pinned fallback version, archive packaging, release
tag shape and asset naming. Upstream publishes `v<version>` tags with a single
`dxvk-<version>.tar.gz`; the gplasync fork publishes `DXVK-ALL-<version>-1` tags
with several zips, so `TryAssetUrl` scores them — MSVC over GCC, SSE4.2 over
SSE2, `INTEL64` over the rest, and `AMD64`-only assets rejected because they
hold no 32-bit wrapper. `FromId` maps a persisted setting back to a variant and
falls back to upstream for anything unknown.

**`TarArchive`** (`Core/Archive/TarArchive.cs`) — a minimal streaming tar reader
used only by the upstream DXVK install path. It handles ustar and GNU headers, `L` long-name
members, the ustar prefix field, base-256 sizes and octal size fields, and writes
only the requested member; every other member is skipped over. A member matches
when its path equals the requested path or ends with it, so the
`dxvk-<version>/` folder prefix in the published archive is tolerated.

**`ZipArchive`** (`Core/Archive/ZipArchive.cs`) — the gplasync counterpart. It
opens the download with the BCL `System.IO.Compression.ZipArchive` in read mode
and extracts the requested entry, matching by path or path suffix so a wrapper
directory prefix is tolerated as well. Zero-length entries are skipped so a
directory record can never win the match.

### 5.4 The Blazor UI (`wwwroot`)

`index.html` loads `blazor.webview.js` and mounts the `Home` component at `#app`;
`app.css` carries the dark theme (`--bg #101114`, accent `#9c87ff`, etc.).

`wwwroot/app.js` is a build artifact: it is compiled by `tsc` from
`Scripts/app.ts` via the `BuildTypeScript` MSBuild target (which bootstraps
Node.js through `Install-TypeScript.ps1` when `node_modules` is missing, then
runs `npm run build`). `Scripts/app.ts` exposes the `window.laaPatcher` interop
surface and is covered by `DXVKManager.Desktop.Tests/JavaScript` (run with
`npm test`). The UI is otherwise pure Blazor — all logic lives in the C#
services.

Every long operation goes through `PatchTab.RunAsync`, which sets a `busy` flag,
runs the work on `Task.Run`, and marshals `PatchProgress` reports back with
`InvokeAsync(StateHasChanged)`. `ProgressOverlay.razor` renders the blocking
overlay (phase, percentage, current file) driven by those values, styled by the
`.progress-overlay` / `.progress-track` / `.progress-fill` rules in `app.css`.
`PatchAll` builds the staged tree first when `ReplaceOriginals` is off, so
"Apply to all" and "Build patched tree" stay consistent. The button's gate is
`PatchService.CanLaunch`, which needs only a resolved game folder when
`ReplaceOriginals` is on and otherwise also requires a current staged tree;
`Launch` re-checks with `PatchService.LaunchNeedsBuild` and, when the patch is
missing or stale, clears `staged` and refreshes so the button disables itself
instead of starting an unpatched process. It then passes the checkbox state to
`PatchService.LaunchPatchedAsync`, so replace mode launches the game file directly
without building the staged tree. `LoadSteamArguments` fills the launch-argument field from
`PatchService.SteamLaunchArguments()`.

Each target row also carries a **Revert** button next to "Apply LAA", and the
button row carries **Revert all**, wired to `RevertOne`/`RevertAll` →
`PatchService.RestoreAsync`. Both are gated by `PatchService.CanRevert`, which follows
the mode the same way `RestoreAsync` does: the staged copy in folder mode, the
`.laabak` backup or `.laapatched` copy in place when the originals are replaced.
"Revert all" is enabled while any target passes that gate and restores only those.

---

## 6. End-to-end patch flow

1. App starts → settings load → `PatchService.ResolveGameDirectory()` finds the
   game via registry + library folders (or the saved override).
2. UI calls `Inspect` → each target shows as `unpatched` (or already patched).
3. User patches:
   - **Staged mode (default)**: `BuildStagingAsync` mirrors the game folder into
     `.laapatched` with hard links and writes patched binaries there; originals
     untouched.
   - **Replace mode**: `Apply` patches the binary in place, keeps `.laabak`,
     and stores a `.laapatched` copy for the launch script.
4. User writes the launch script (`WriteLaunchScriptAsync`) and pastes the generated
   launch option (`BuildLaunchOption`) into Steam's launch options, so every
   launch re-applies the patch and survives "verify integrity".
5. Or the user launches directly with `LaunchPatchedAsync` — the button is enabled
   whenever a game folder is resolved and either `ReplaceOriginals` is on or
   `StagingIsCurrent` holds, and re-checks on click. Replace mode starts the
   in-place patched game file; folder mode builds the staged tree if needed and
   starts the staged copy.
6. Optionally the user installs DXVK from the Patch tab; the wrapper lands in
   whichever folder currently holds the patch.

---

## 7. Notable design decisions

- **Core is UI-free** so the PE logic is unit-testable without WPF or WebView2.
- **Staging by default** — the game folder's real binaries are never modified
  unless the user explicitly enables `ReplaceOriginals`.
- **Hard links instead of copies** — multi-GB games mirror cheaply.
- **Launch script instead of a service** — no installed component is required;
  the `.bat` + `%command%` trick re-applies the patch on every Steam launch.
- **Idempotent patching** — `TrySetLargeAddressAware` refuses to rewrite an
  already-flagged image, and `Apply` reports "Already patched." instead of
  failing.
- **Bounded log** — the startup log trims itself past 10 MB rather than growing
  unbounded.

---

## 8. Build, run, test

```powershell
dotnet restore DXVKManager.slnx
dotnet build DXVKManager.Desktop/DXVKManager.Desktop.csproj --configuration Release
dotnet run --project DXVKManager.Desktop/DXVKManager.Desktop.csproj
dotnet test DXVKManager.Desktop.Tests/DXVKManager.Desktop.Tests.csproj
```

CI (`.github/workflows/ci.yml`) runs the same restore/build/test plus a
`dotnet list package --vulnerable` check. Releases
(`.github/workflows/release.yml`) publish a self-contained `win-x64` zip on `v*`
tags.

## 9. Testing (`DXVKManager.Desktop.Tests`)

`PePatchTests.cs` builds synthetic 512-byte PE images and covers:

- PE32 parsing: machine, `DllCharacteristics`, offset `+70`.
- PE32+ offset selection (`+68`).
- Flag setting and idempotency.
- Rejection of non-PE files.
- The full `Apply` → backup → re-apply → `Restore` cycle on a real temp file.
- Missing-file handling.

`DXVKInstallerTests.cs` feeds a synthetic tar archive through the installer's
`Func<Stream>` seam, so no test touches the network. It covers extraction of the
`x32` wrapper plus the generated `dxvk.conf`, overwriting an existing wrapper,
failure when the archive has no `x32` member or the folder is missing, removal,
`Inspect`, the documented configuration text, the `dxvk-<version>/` folder
prefix, per-chunk download progress, the stall timeout, installing from a
mocked `releases/latest` response, the pinned fallback when that request fails,
the downgrade guard and its upgrade counterpart, removal of the version marker,
and the per-step log. `DXVKReleaseTests.cs` covers tag parsing, the archive URL,
a malformed payload, and `DXVKVersion` comparisons.

`DXVKVariantTests.cs` covers the variant layer: the two variants' ids, tags,
asset names and download URLs, `FromId` falling back to upstream for an unknown
or empty id, gplasync tag parsing including the trailing build number, asset
selection preferring the MSVC SSE4.2 `INTEL64` zip and rejecting `AMD64`-only
and non-Windows assets, zip extraction of `x32/d3d9.dll` through a leading
folder, the two-line gplasync marker against upstream's single line, an install
from a synthetic gplasync release, and the downgrade guard treating a variant
switch as neither an upgrade nor a downgrade.

`DXVKVariantSelectionTests.cs` covers the dropdown's seeding: the variant read back from a
`dxvk.version` marker, a marker without a variant line counting as upstream, no re-seed while
the folder is unchanged, the persisted fallback when no wrapper is installed, and a re-seed
after an install of another build.

`DXVKDirectoryTests.cs` pins the install-location rule: `.laapatched` when a
patched tree exists, the game folder otherwise. `GameTreeMirrorTests.cs` covers
progress reporting and the staging folder being skipped.
`SteamLaunchOptionsTests.cs` covers reading AppID 550's options, a missing app
node, and ignoring other apps' options.
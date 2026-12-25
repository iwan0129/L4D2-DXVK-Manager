# L4D2 LAA Patcher

[![CI](https://github.com
/iwan0129/L4D2-LAA-Patcher/actions/workflows/
ci.yml/badge.svg)](https://github.com/iwan012
9/L4D2-LAA-Patcher/actions/workflows/ci.yml)


<p align="center">
  <img src="LAAPatcher.De
sktop/Resources/LAAPatcher.png" alt="L4D2 LAA
 Patcher logo" width="144">
</p>

<p align="c
enter">
  <strong>A LargeAddressAware patcher
 for Left 4 Dead 2</strong><br>
  Patches the
 game's 32-bit binaries with the LAA flag so 
the engine can address
  more than 2 GB of me
mory — which is what keeps the game stable 
when many
  high-resolution mods are loaded. It can also install [DXVK 3.2.1](https://github.com/doitsujin/dxvk/releases) beside the patch, so the 32-bit Direct3D 9 game runs on Vulkan for better stability and lower memory use with heavy mod loads.

</p>

The app never destroys the original gam
e files: by default it patches a
hard-linked 
staging tree inside the game folder and can a
lso emit a
Steam launch option that re-applie
s the patch on every launch, so Steam's
"veri
fy integrity of game files" cannot undo it.


> Unofficial fan-made tool. Left 4 Dead 2 is 
a trademark of Valve Corporation.
> This proj
ect is not affiliated with or endorsed by Val
ve.

## Contents

- [Features](#features)
- [
Requirements](#requirements)
- [Build](#build
)
- [Run](#run)
- [Publish](#publish)
- [Arch
itecture](#architecture)
- [Configuration](#c
onfiguration)
- [Testing](#testing)
- [Codeba
se guide](#codebase-guide)

## Features

- **
Game auto-discovery** — finds the Steam ins
tall via the registry
  (`HKLM\SOFTWARE\WOW64
32Node\Valve\Steam` and the `CurrentUser` key
s), then walks
  every library folder from `c
onfig\libraryfolders.vdf` looking for
  `stea
mapps\common\Left 4 Dead 2`. A manual directo
ry override is available.
- **PE inspection**
 — reports each target binary as `patched`,
 `unpatched`,
  `missing`, `not 32-bit` or `u
nreadable`, with the current `DllCharacterist
ics`
  value and the offset it was read from.

- **LAA patching** — sets the `IMAGE_DLLCH
ARACTERISTICS_LARGE_ADDRESS_AWARE`
  (`0x0020
`) flag in the optional header of `left4dead2
.exe` and `bin\engine.dll`.
  Patching is ide
mpotent; already-patched binaries are reporte
d, not re-written.
- **Backups** — every in
-place patch keeps a `.laabak` copy of the or
iginal
  binary (configurable), and restore s
imply copies it back.
- **Staging tree** — 
with `ReplaceOriginals` off (the default), th
e app builds
  `<game>\.laapatched` as an NTF
S hard-link mirror of the whole game folder a
nd
  writes the patched binaries into it. Sev
eral gigabytes cost directory entries,
  not 
disk space, and the originals are never touch
ed.
- **Launch script workaround** — genera
tes `l4d2_laa.bat` in the game folder,
  whic
h copies the patched images (`.laapatched` su
ffix) back over the game
  files before launc
hing, plus the ready-made Steam launch option

  `"<game>\l4d2_laa.bat" %command%`.
- **Dir
ect launch** — can start the staged executa
ble itself with configurable
  launch argumen
ts (default `-noms -steam`). The Launch butto
n stays disabled
  until a valid patch is ins
talled, and re-checks on click.
- **Steam lau
nch options reader** — `Load Steam options`
 reads the per-game
  launch options Steam ha
s stored for AppID 550
  (`%LOCALAPPDATA%\Ste
am\userdata\<id>\config\config.vdf`) and fill
s the launch
  argument field with them, so a
 direct launch uses the same options as a Ste
am
  launch.
- **DXVK** — downloads the [DX
VK 3.2.1](https://github.com/doitsujin/dxvk/r
eleases)
  release archive, extracts only the
 32-bit `x32/d3d9.dll` wrapper (the game is
 
 32-bit) into the patch folder — `.laapatch
ed` when a patched tree exists,
  otherwise t
he game folder next to `left4dead2.exe` — a
nd writes a `dxvk.conf`
  beside it with `d3d
9.maxFrameLatency = 1`, `d3d9.textureMemory =
 1024`,
  `d3d9.forceSwapchainMSAA = 2`, `dxv
k.enableNvLowLatency2 = True` and
  `d3d9.ada
pterGroups = True`. The Patch tab shows wheth
er DXVK is already
  installed and offers Ins
tall/Remove; Remove deletes both files. The i
nstall
  overlay reports real download progre
ss in bytes and percent
  (`3.1 MB / 17.8 MB 
(17%)`), and a stalled connection fails after
 30 seconds
  with a clear message instead of
 hanging.
- **Responsive UI** — every long 
operation (building the patched tree, patchin
g
  binaries, launching, DXVK install/remove,
 refresh) runs off the UI thread and
  shows 
a progress overlay with the current phase, pe
rcentage and file.
  "Apply to all" builds th
e patched tree first when the folder variant 
is in
  use, so every copy is handled consist
ently.
- **Settings persistence** — game ov
erride, backups, launch script name,
  launch
 arguments, replace-originals mode and window
 geometry are stored in
  `%LOCALAPPDATA%\L4D
2 LAA Patcher\settings.json`.
- **Bounded log
ging** — a 10 MB-capped log file in the dat
a directory, trimmed
  instead of growing unb
ounded.

## Requirements

- Windows 10 (17763
+) x64
- [.NET 11 SDK](https://dotnet.microso
ft.com/download/dotnet/11.0) for building
- W
ebView2 Runtime (preinstalled on Windows 11 a
nd current Windows 10)
- Left 4 Dead 2 (Steam
 AppID 550)

## Build

```powershell
dotnet r
estore LAAPatcher.slnx
dotnet build LAAPatche
r.Desktop/LAAPatcher.Desktop.csproj --configu
ration Release
```

## Run

```powershell
dot
net run --project LAAPatcher.Desktop/LAAPatch
er.Desktop.csproj
```

## Publish

```powersh
ell
dotnet publish LAAPatcher.Desktop/LAAPatc
her.Desktop.csproj `
  --configuration Releas
e --runtime win-x64 --self-contained true `
 
 --output publish
```

The app publishes as a
 single self-contained executable
(`PublishSi
ngleFile`, `IncludeAllContentForSelfExtract`)
.

## Architecture

```
LAAPatcher.slnx
├�
�─ Core/                      # patching lo
gic, no WPF/Blazor dependencies
│   ├─�
�� Pe/
│   │   ├── PeImage.cs      
   # PE parsing + DllCharacteristics flag edi
ting
│   │   ├── LAAPatcher.cs     
 # Inspect / Apply / Restore with .laabak bac
kups
│   │   └── PeTargetStatus.cs 
 # per-binary state record
│   ├── Ar
chive/
│   │   └── TarArchive.cs   
   # minimal tar reader for the DXVK release 
archive
│   ├── Game/
│   │   ├
── SteamLocator.cs    # registry + librar
yfolders.vdf discovery
│   │   ├── 
SteamLaunchOptions.cs # reads AppID 550 launc
h options from config.vdf
│   │   ├─�
�� L4D2Targets.cs     # AppID 550, target bin
ary list
│   │   ├── GameTreeMirror
.cs  # NTFS hard-link staging mirror
│   �
�   ├── PatchProgress.cs   # progress r
ecord reported during staging/patching
│   
│   └── Dxvk.cs            # DXVK dow
nload/extract/remove for the patch folder
│
   └── Diagnostics/
│       └──
 BoundedFileLogger.cs
├── LAAPatcher.De
sktop/        # WPF shell + Blazor WebView UI

│   ├── Services/
│   │   ├─
─ PatchService.cs    # staging, launch scri
pt, launch, restore
│   │   └── Set
tingsService.cs # persisted PatcherSettings
�
��   ├── Components/            # Home,
 PatchTab, LaunchOptionTab, ProgressOverlay
�
��   ├── MainWindow.xaml(.cs)   # windo
w chrome, bounds persistence
│   ├── 
Scripts/app.ts         # TypeScript interop s
ource (compiled to wwwroot)
│   └── w
wwroot/               # Blazor UI (index.html
, app.css, app.js)
└── LAAPatcher.Deskt
op.Tests/  # MSTest unit tests + JavaScript i
nterop tests
```

Key design decisions:

- **
`Core` is UI-free.** All patching, discovery 
and mirroring live in plain
  classes compile
d into both the app and the test project, so 
the PE logic is
  testable without WPF.
- **S
taging over in-place patching.** The default 
mode leaves the game folder's
  real binaries
 untouched; the patched images live in `.laap
atched`.
- **Hard links, not copies.** `GameT
reeMirror.Build` recreates the staging tree
 
 as hard links, so rebuilds are cheap and the
 game's multi-GB content is not
  duplicated.

- **Launch script for Steam verify.** Becaus
e "verify integrity" restores the
  depot's o
riginal binaries, the generated `l4d2_laa.bat
` re-copies the patched
  images before every
 launch via the `%command%` launch option.
- 
**DXVK beside the patch, not the game.** The 
wrapper is written into
  `.laapatched` when 
a patched tree exists, so removing or rebuild
ing the patch
  also removes DXVK and the gam
e folder never gains a stray `d3d9.dll`.

## 
Configuration

Settings are stored in `%LOCAL
APPDATA%\L4D2 LAA Patcher\settings.json`:

| 
Setting | Default | Meaning |
|---|---|---|
|
 `GameDirectoryOverride` | auto-detected | Ma
nual game folder, wins over discovery |
| `Ke
epBackups` | `true` | Keep `.laabak` copies o
n in-place patches |
| `LaunchScriptName` | `
l4d2_laa.bat` | Generated launch script name 
|
| `ReplaceOriginals` | `false` | Patch in p
lace instead of staging |
| `LaunchArguments`
 | `-noms -steam` | Arguments for direct laun
ches |
| `Bounds` | — | Last window geometr
y (DIPs) |

## Testing

```powershell
dotnet 
test LAAPatcher.Desktop.Tests/LAAPatcher.Desk
top.Tests.csproj
npm test --prefix LAAPatcher
.Desktop   # TypeScript interop tests (node -
-test)
```

The .NET suite covers PE parsing 
(PE32 and PE32+ offsets), flag setting and
id
empotency, non-PE rejection, and the full app
ly → backup → restore cycle;
DXVK install
/remove/inspect, the `.laapatched` install-lo
cation rule, byte-level
download progress and
 the stall timeout; the hard-link mirror's pr
ogress
reporting; and the Steam launch-option
 reader. The npm suite runs `tsc` and
then te
sts the compiled `wwwroot/app.js`.

## Codeba
se guide

See [docs/CODEBASE.md](docs/CODEBAS
E.md) for a file-by-file walkthrough.

## CI 
and releases

- `.github/workflows/ci.yml` �
� restore, build, test and vulnerability chec
k on
  every push to `main` and every pull re
quest.
- `.github/workflows/release.yml` — 
on a `v*` tag (or manual dispatch) publishes

  a self-contained `win-x64` zip and creates 
a GitHub release.
- `.github/skills/` — age
nt skills describing the project's convention
s.


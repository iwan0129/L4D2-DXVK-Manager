---
name: game-discovery-and-staging
description: Use when changing Steam/game directory discovery, the target binary resolution, the hard-linked staging tree, or the launch-script workaround.
---

# Game discovery and staging

## Where the logic lives

- `Core/Game/SteamLocator.cs` — registry lookup
  (`HKLM\SOFTWARE\WOW6432Node\Valve\Steam`, then `HKLM\SOFTWARE\Valve\Steam`, then
  `HKCU\SOFTWARE\Valve\Steam`) and `libraryfolders.vdf` parsing. The VDF parser
  takes the **last quoted token** of each line as the library path and un-escapes
  `\\`; the install path is always included.
- `Core/Game/L4D2Targets.cs` — `AppId = 550`, `GameFolderName = "Left 4 Dead 2"`,
  `FindGameDirectory()` walks libraries for
  `<library>\steamapps\common\Left 4 Dead 2\left4dead2.exe`.
- `Core/Game/GameTreeMirror.cs` — `Build()` recreates the destination as an NTFS
  hard-link mirror, skipping the listed root entries.
- `DXVKManager.Desktop/Services/PatchService.cs` — ties discovery to patching:
  `ResolveGameDirectory`, `BuildStaging`, `StagingIsCurrent`, `LaunchPatched`,
  `BuildLaunchScript` / `WriteLaunchScript` / `BuildLaunchOption`.

## Rules

- Discovery must never throw on a missing or unreadable registry key or VDF; fall
  back gracefully (install path only, or null).
- The staging folder is `.laapatched` inside the game directory
  (`PatchService.StagingFolderName`). Keep it in the skip list when mirroring so
  the tree does not mirror itself.
- Staged files are hard links to the originals; `BuildStaging` must delete the
  link and copy the real file before patching, or the patch would write through
  to the original.
- The launch script exists because Steam's "verify integrity" restores the depot's
  original binaries. It copies each `.laapatched` image back over its target
  before running `%*`, and the Steam launch option is
  `"<game>\l4d2_laa.bat" %command%`. Do not change the `%command%` contract.
- `LaunchPatched` starts the executable `LaunchTarget` names: the staged copy
  with the staging directory as working directory in folder mode, the in-place
  game file with the game directory otherwise. Never build the staged tree in
  replace mode, and keep the working directory next to the executable or the
  game will not find its assets.

## Tests

Discovery and mirroring are I/O-bound and currently untested; the PE layer is
covered by `PePatchTests.cs`. If you add logic here, prefer extracting a pure
helper and testing it. Run
`dotnet test DXVKManager.Desktop.Tests/DXVKManager.Desktop.Tests.csproj`.
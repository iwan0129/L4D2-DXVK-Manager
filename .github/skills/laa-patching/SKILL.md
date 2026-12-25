---
name: laa-patching
description: Use when changing the PE patching logic, the LargeAddressAware flag handling, backups, restore, or the target binary list.
---

# LAA patching

## Where the logic lives

- `Core/Pe/PeImage.cs` — in-memory PE parsing and the only field that matters,
  `DllCharacteristics`. Offsets are derived from the optional-header magic:
  `+70` for PE32 (`0x010B`), `+68` for PE32+ (`0x020B`). The flag constant is
  `LargeAddressAwareFlag = 0x0020`; 32-bit detection compares the machine field
  against `MachineI386 = 0x014C`.
- `Core/Pe/DxvkManager.cs` — file-level `Inspect` / `Apply` / `Restore`.
  `BackupSuffix` is `.laabak`; `Apply` keeps a backup only when `keepBackup` is
  true and reports `Changed = false` with "Already patched." when the flag is set.
- `Core/Pe/PeTargetStatus.cs` — the per-binary state record; `ShortState` and
  `Patchable` drive the UI wording.
- `Core/Game/L4D2Targets.cs` — `GetTargetPaths()` lists the binaries to patch,
  in report order: `left4dead2.exe` then `bin\engine.dll`.

## Rules

- Keep patching idempotent: never rewrite an image that already carries the flag;
  return the "Already patched." outcome instead.
- `left4dead2.exe` is the process image and therefore the binary that decides the
  2 GB address limit; `engine.dll` is patched because the game loads it into the
  same process. Do not drop either target without a reason.
- Only 32-bit images are patchable. A PE32+ or non-PE file must be reported, not
  patched.
- Do not touch file layout or section data — the patch is a single
  `DllCharacteristics` bit OR; anything wider belongs in a new, explicit change.
- Backups are opt-in per call (`keepBackup`); the staging tree passes `false`
  because it is disposable.

## Tests

`DxvkManager.Desktop.Tests/PePatchTests.cs` builds synthetic 512-byte PE images.
Cover PE32 and PE32+ offsets, flag setting, idempotency, non-PE rejection, and the
apply → backup → restore cycle. Run
`dotnet test DxvkManager.Desktop.Tests/DxvkManager.Desktop.Tests.csproj` after any
change to `Core/Pe`.
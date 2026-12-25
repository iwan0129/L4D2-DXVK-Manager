---
name: windows-desktop-integration
description: Use when changing the WPF window chrome, Blazor WebView hosting, window bounds, resize behaviour, or single-instance startup.
---

# Windows desktop integration

## Where the logic lives

- `DXVKManager.Desktop/App.xaml.cs` — startup, per-user single-instance `Mutex`
  (`DXVKManager.<domain>.<user>`), DI registration (`AddWindowsFormsBlazorWebView`,
  `PatchService`, `SettingsService` singletons), and handled
  `DispatcherUnhandledException` that logs to `startup.log`.
- `DXVKManager.Desktop/MainWindow.xaml.cs` — borderless chrome, custom
  min/max/close buttons, bounds persistence, and the Win32 message hooks.
- `DXVKManager.Desktop/MainWindow.xaml` — the chrome layout and the
  `Width`/`Height` that `InitialWidthDips`/`InitialHeightDips` must match.
- `DXVKManager.Desktop/wwwroot/` — the Blazor UI mounted at `#app`.

## Rules

- The window is borderless. `WM_GETMINMAXINFO` must clamp to the monitor work area
  and re-apply `MinWidth`/`MinHeight`, otherwise a maximized window covers the
  taskbar and edge-resize stops working.
- During resize, swap the WebView for the placeholder (`WM_SIZING` → hide,
  `WM_EXITSIZE_MOVE` → show); WebView2 does not redraw cleanly frame by frame.
- The window is briefly maximized at `OnSourceInitialized` so WPF does not lay it
  out at the work-area size before the WebView2 host exists; `OnContentRendered`
  then restores saved geometry or centres the designed size.
- Only non-maximized geometry is worth persisting; a maximized window reports the
  monitor rect as its size.
- The Blazor file provider is overridden to serve `wwwroot` from the executable
  directory — required for single-file publishing. Do not remove it.
- Keep `InitialWidthDips`/`InitialHeightDips` in sync with the XAML
  `Width`/`Height`.

## Tests

The chrome is UI-bound and not unit-tested; verify by running
`dotnet run --project DXVKManager.Desktop/DXVKManager.Desktop.csproj` and checking
resize, maximize, and restart-restore behaviour.
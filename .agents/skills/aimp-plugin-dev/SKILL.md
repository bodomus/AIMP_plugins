---
name: aimp-plugin-dev
description: >-
  Guides development and modification of C# (.NET Framework 4.8 + WPF) plugins
  for AIMP 5 (x64) using AimpSDK-X64 (aimp_dotnet). Use when implementing or
  debugging AIMP services, menus, actions, playlists, Music Library reading,
  Local.adb parsing, or WPF windows hosted inside AIMP.
---

# AIMP 5 (x64) C# Plugin Development (`aimp_dotnet`)

Use this runbook whenever adding features or fixing bugs in C# plugins targeting `AimpSDK-X64` (`5.3.2394.5`, `net48`, `x64`).

## Core SDK Patterns

### 1. Plugin Entry Point & Lifecycle
- Inherit from `AIMP.SDK.AimpPlugin` and decorate with `[AimpPlugin(name, author, version, AimpPluginType = AimpPluginType.Addons, Description = "...")]`.
- Create actions and menu items via `Player.Core.CreateObject(...)` (not the obsolete `ServiceActionManager.CreateAction()`):
  ```csharp
  var res = Player.Core.CreateObject(AimpObjectType.AimpAction);
  if (res.ResultType == ActionResultType.OK && res.Result is IAimpAction action) { ... }

  var menuRes = Player.Core.CreateObject(AimpObjectType.AimpMenuItem);
  if (menuRes.ResultType == ActionResultType.OK && menuRes.Result is IAimpMenuItem item) { ... }
  ```
- Register menu items with `Player.ServiceMenuManager.Add(ParentMenuType.PlayerMainFunctions, item)` and optionally `ParentMenuType.MlMainFunctions`.
- Always clean up in `Dispose()`: close open windows, unsubscribe events, call `Player.ServiceMenuManager.Delete(item)`, and dispose SDK objects.

### 2. Threading Rules
- Execute **all** AIMP SDK service calls on AIMP's main (UI) thread.
- Run disk I/O, metadata scanning, and binary parsing inside `Task.Run(..., cancellationToken)` so AIMP's UI never freezes.

### 3. WPF Windows Hosted in AIMP (Native Delphi/Win32 Loop)
- Reference `WindowsFormsIntegration` (`<UseWPF>true</UseWPF>` + `<UseWindowsForms>true</UseWindowsForms>`).
- In the window constructor:
  1. Attach AIMP's main window handle as owner:
     `new WindowInteropHelper(this) { Owner = Player.Win32Manager.GetAimpHandle() };`
  2. Enable keyboard handling for modeless WPF windows inside a Win32 message loop:
     `ElementHost.EnableModelessKeyboardInterop(this);`
- Without step 2, `Tab`, `Backspace`, `Enter`, and text/date input in `DatePicker` break inside AIMP.

### 4. Reading AIMP Music Library
- `IAimpLocalDataStorage` in `aimp_dotnet` does **not** expose `IAimpDataProvider`.
- Combine two sources for complete coverage:
  1. Official API: `Player.ServiceMusicLibraryUi.GetFiles(FilesType.All)` (returns currently visible ML files).
  2. Read-only `Local.adb` extraction via `Player.Core.GetPath(AimpCorePathType.Audiolibrary)`: open with `FileAccess.Read` and `FileShare.ReadWrite | FileShare.Delete`. Never modify `Local.adb`.

### 5. Creating a Playlist & Starting Playback
- Wrap bulk additions in `playlist.BeginUpdate()` / `playlist.EndUpdate()`.
- Pass `PlaylistFlags.NoAsync` to `playlist.AddList(...)` so tracks exist synchronously before calling `Player.ServicePlayer.Play(firstItem)`.

## Validation
1. Build Release x64 with zero warnings: `dotnet build AimpDateLibrary.sln -c Release`
2. Run unit tests: `dotnet test AimpDateLibrary.sln -c Release`

---
name: aimp-plugin-deploy
description: >-
  Builds, tests, packages, and deploys AIMP 5 (x64) C# plugins built with
  aimp_dotnet into a distributable folder or directly into an AIMP Plugins
  directory. Use when preparing a release bundle, installing a plugin into AIMP,
  or troubleshooting why AIMP does not detect a compiled .NET plugin.
---

# Packaging & Deploying AIMP 5 (x64) `aimp_dotnet` Plugins

AIMP loads native DLLs whose filename matches their plugin folder (`Plugins\<PluginName>\<PluginName>.dll`). Because `aimp_dotnet` bridges native AIMP to a managed .NET Framework 4.8 assembly, raw `bin/` output will **not** load in AIMP without renaming.

## Required Deployment Layout

```text
<AIMP_DIR>\Plugins\<PluginName>\
├── <PluginName>.dll         # Renamed copy of aimp_dotnet.dll (native x64 loader)
├── <PluginName>_plugin.dll  # Renamed copy of the compiled managed C# DLL
└── AIMP.SDK.dll             # Managed SDK assembly (+ any extra NuGet DLLs)
```

## Steps

1. Build and test in `Release | x64`:
   ```powershell
   dotnet build AimpDateLibrary.sln -c Release
   dotnet test AimpDateLibrary.sln -c Release
   ```
2. Package into `dist\AimpDateLibrary`:
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\scripts\Deploy-Plugin.ps1 -Configuration Release
   ```
3. Or deploy directly into a local AIMP 5 (x64) installation:
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\scripts\Deploy-Plugin.ps1 -Configuration Release -AimpDir "C:\Path\To\AIMP"
   ```

## Validation & Troubleshooting

- Verify the output directory contains `<PluginName>.dll` (~850 KB native `aimp_dotnet` loader), `<PluginName>_plugin.dll` (managed assembly), and `AIMP.SDK.dll`.
- If AIMP does not show the plugin under *Settings → Plugins → Addons*:
  - Confirm AIMP is **64-bit (x64)** — 32-bit AIMP cannot load `AimpSDK-X64`.
  - Confirm the folder name exactly matches `<PluginName>` (e.g., `Plugins\AimpDateLibrary\AimpDateLibrary.dll`).
  - Confirm `aimp_dotnet.dll` was renamed to `<PluginName>.dll`, not left as `aimp_dotnet.dll`.

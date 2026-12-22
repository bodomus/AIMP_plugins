---
name: aimp-new-plugin
description: >-
  Scaffolds a new AIMP 5 (x64) C# plugin and matching xUnit test project inside
  the AIMP_plugins repository. Use when the user asks to add a new plugin to
  this repository.
---

# Adding a New Plugin to `AIMP_plugins`

Use this procedure when adding another AIMP 5 (x64) plugin alongside `AimpDateLibrary`.

## Steps

1. **Create project folders** following the monorepo convention:
   - `src/<PluginName>/<PluginName>.csproj`
   - `tests/<PluginName>.Tests/<PluginName>.Tests.csproj`
2. **Configure `<PluginName>.csproj`**:
   - Target `net48`, `<PlatformTarget>x64</PlatformTarget>`, `<Platforms>x64</Platforms>`, `<LangVersion>latest</LangVersion>`, `<Nullable>enable</Nullable>`, `<CopyLocalLockFileAssemblies>true</CopyLocalLockFileAssemblies>`.
   - Add `<PackageReference Include="AimpSDK-X64" Version="5.3.2394.5" />`.
   - If the plugin has a WPF UI, set `<UseWPF>true</UseWPF>`, `<UseWindowsForms>true</UseWindowsForms>`, and `<Reference Include="WindowsFormsIntegration" />`.
   - Add `InternalsVisibleTo` for `<PluginName>.Tests`.
3. **Separate pure logic from AIMP SDK**:
   - Keep filesystem/network/filtering logic behind interfaces (`Services/`) so unit tests run without AIMP.
   - Implement the `AimpPlugin` subclass in `src/<PluginName>/<PluginName>Plugin.cs` following the `aimp-plugin-dev` skill.
4. **Register in solution & deploy script**:
   - Add both projects to the `.sln` under `Debug|x64` and `Release|x64`.
   - Extend or parameterize `scripts/Deploy-Plugin.ps1` with `-PluginName` if deploying multiple plugins.
5. **Verify**:
   - `dotnet build -c Release` (0 warnings, 0 errors)
   - `dotnet test -c Release` (all tests pass)
   - Verify packaged output layout with the `aimp-plugin-deploy` skill.

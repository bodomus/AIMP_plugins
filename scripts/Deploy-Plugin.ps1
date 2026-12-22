[CmdletBinding()]
Param(
    [ValidateSet("Debug", "Release")]
    [string] $Configuration = "Release",

    [string] $AimpDir = "",

    [string] $OutputDir = ""
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$pluginName = "AimpDateLibrary"
$buildOutput = Join-Path $repoRoot "src\$pluginName\bin\x64\$Configuration\net48"

if (-not (Test-Path $buildOutput)) {
    throw "Сборка не найдена по пути '$buildOutput'. Сначала выполните: dotnet build -c $Configuration"
}

$aimpDotNetDll = Join-Path $buildOutput "aimp_dotnet.dll"
$aimpSdkDll = Join-Path $buildOutput "AIMP.SDK.dll"
$managedPluginDll = Join-Path $buildOutput "$pluginName.dll"

foreach ($required in @($aimpDotNetDll, $aimpSdkDll, $managedPluginDll)) {
    if (-not (Test-Path $required)) {
        throw "Не найден обязательный файл сборки: $required"
    }
}

if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    if (-not [string]::IsNullOrWhiteSpace($AimpDir)) {
        $OutputDir = Join-Path $AimpDir "Plugins\$pluginName"
    }
    else {
        $OutputDir = Join-Path $repoRoot "dist\$pluginName"
    }
}

if (-not (Test-Path $OutputDir)) {
    New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null
}

# Правило загрузки aimp_dotnet для AIMP 5 (x64):
# 1) Нативный загрузчик aimp_dotnet.dll переименовывается в <PluginName>.dll (его загружает AIMP).
# 2) Управляемая .NET-сборка плагина переименовывается в <PluginName>_plugin.dll.
# 3) AIMP.SDK.dll и остальные зависимости копируются рядом.
Copy-Item $aimpDotNetDll -Destination (Join-Path $OutputDir "$pluginName.dll") -Force
Copy-Item $managedPluginDll -Destination (Join-Path $OutputDir "${pluginName}_plugin.dll") -Force
Copy-Item $aimpSdkDll -Destination (Join-Path $OutputDir "AIMP.SDK.dll") -Force

$extraDlls = Get-ChildItem -Path $buildOutput -Filter "*.dll" |
    Where-Object { $_.Name -notin @("aimp_dotnet.dll", "AIMP.SDK.dll", "$pluginName.dll") }
foreach ($dll in $extraDlls) {
    Copy-Item $dll.FullName -Destination (Join-Path $OutputDir $dll.Name) -Force
}

if ($Configuration -eq "Debug") {
    Get-ChildItem -Path $buildOutput -Filter "*.pdb" | ForEach-Object {
        Copy-Item $_.FullName -Destination (Join-Path $OutputDir $_.Name) -Force
    }
}

Write-Host "Готово! Плагин упакован в: $OutputDir"
Get-ChildItem -Path $OutputDir | Select-Object Name, Length | Format-Table -AutoSize
